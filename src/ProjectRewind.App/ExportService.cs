using System.Text;
using System.Text.Json;

namespace ProjectRewind.App;

internal static class ExportService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true
    };

    internal static (
        IReadOnlyList<RecallSnapshotRecord> Snapshots,
        IReadOnlyList<ContextClusterSummary> Clusters,
        IReadOnlyList<PinnedMomentRecord> PinnedMoments,
        string ScopeDescription) GatherExportData(
        SqliteRecallStore store,
        ExportOptions options,
        TimeZoneInfo? timeZone = null)
    {
        TimeZoneInfo tz = timeZone ?? TimeZoneInfo.Local;

        switch (options.Scope)
        {
            case ExportScopeKind.ContextCluster when options.ClusterId is long cid:
            {
                ContextClusterDetail? detail = store.GetContextClusterDetail(cid);
                if (detail is null)
                {
                    return (Array.Empty<RecallSnapshotRecord>(), Array.Empty<ContextClusterSummary>(), Array.Empty<PinnedMomentRecord>(), "Empty Context Cluster");
                }

                var snapIds = detail.Snapshots.Select(s => s.Id).ToHashSet();
                var pins = store.ListPinnedMoments(500).Where(p => snapIds.Contains(p.SnapshotId)).ToArray();
                return (detail.Snapshots, new[] { detail.Summary }, pins, $"Cluster: {detail.Summary.Label}");
            }

            case ExportScopeKind.SearchResults:
            {
                IReadOnlyList<long> ids = options.SearchSnapshotIds ?? Array.Empty<long>();
                IReadOnlyList<RecallSnapshotRecord> snaps = store.QuerySnapshotsByIds(ids);
                var snapSet = snaps.Select(s => s.Id).ToHashSet();
                var pins = store.ListPinnedMoments(500).Where(p => snapSet.Contains(p.SnapshotId)).ToArray();
                return (snaps, Array.Empty<ContextClusterSummary>(), pins, $"Search Results ({snaps.Count} snapshot(s))");
            }

            case ExportScopeKind.PinnedMoments:
            {
                IReadOnlyList<PinnedMomentRecord> allPins = store.ListPinnedMoments(500);
                var chosenPins = options.SelectedPinIds is { Count: > 0 }
                    ? allPins.Where(p => options.SelectedPinIds.Contains(p.Id)).ToArray()
                    : allPins.ToArray();
                long[] snapIds = chosenPins.Select(p => p.SnapshotId).Distinct().ToArray();
                IReadOnlyList<RecallSnapshotRecord> snaps = store.QuerySnapshotsByIds(snapIds);
                return (snaps, Array.Empty<ContextClusterSummary>(), chosenPins, $"Pinned Moments ({chosenPins.Length})");
            }

            default:
            {
                DateOnly start = options.StartDate <= options.EndDate ? options.StartDate : options.EndDate;
                DateOnly end = options.StartDate <= options.EndDate ? options.EndDate : options.StartDate;
                DateTime sDt = start.ToDateTime(TimeOnly.MinValue, DateTimeKind.Unspecified);
                DateTime eDt = end.AddDays(1).ToDateTime(TimeOnly.MinValue, DateTimeKind.Unspecified);
                long startMs = new DateTimeOffset(sDt, tz.GetUtcOffset(sDt)).ToUnixTimeMilliseconds();
                long endMs = new DateTimeOffset(eDt, tz.GetUtcOffset(eDt)).ToUnixTimeMilliseconds() - 1;

                IReadOnlyList<RecallSnapshotRecord> snaps = store.QuerySnapshotsInRange(startMs, endMs);
                IReadOnlyList<ContextClusterSummary> clusters = store.ListContextClustersInRange(startMs, endMs);
                IReadOnlyList<PinnedMomentRecord> pins = store.ListPinnedMomentsInRange(startMs, endMs);
                string desc = start == end ? $"{start:yyyy-MM-dd}" : $"{start:yyyy-MM-dd} to {end:yyyy-MM-dd}";
                return (snaps, clusters, pins, desc);
            }
        }
    }

    internal static string GenerateExportContent(
        SqliteRecallStore store,
        ExportOptions options,
        TimeZoneInfo? timeZone = null)
    {
        (IReadOnlyList<RecallSnapshotRecord> snaps,
         IReadOnlyList<ContextClusterSummary> clusters,
         IReadOnlyList<PinnedMomentRecord> pins,
         string scopeDesc) = GatherExportData(store, options, timeZone);

        return options.Format == ExportFormatKind.Json
            ? BuildLosslessJson(options, snaps, clusters, pins, scopeDesc)
            : BuildMarkdown(options, snaps, clusters, pins, scopeDesc, timeZone ?? TimeZoneInfo.Local);
    }

    private static string BuildMarkdown(
        ExportOptions options,
        IReadOnlyList<RecallSnapshotRecord> snapshots,
        IReadOnlyList<ContextClusterSummary> clusters,
        IReadOnlyList<PinnedMomentRecord> pins,
        string scopeDesc,
        TimeZoneInfo tz)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"# ProjectRewind Workflow Export — {scopeDesc}");
        sb.AppendLine();
        sb.AppendLine($"_Generated {DateTimeOffset.Now:yyyy-MM-dd HH:mm} · {snapshots.Count} snapshot(s) · {pins.Count} pinned moment(s)_");
        sb.AppendLine();

        var pinsBySnapshot = pins.GroupBy(p => p.SnapshotId).ToDictionary(g => g.Key, g => g.ToArray());
        var clusterById = clusters.ToDictionary(c => c.Id);

        if (pins.Count > 0)
        {
            sb.AppendLine("## Pinned Moments");
            sb.AppendLine();
            foreach (PinnedMomentRecord pin in pins)
            {
                DateTimeOffset localTs = TimeZoneInfo.ConvertTime(DateTimeOffset.FromUnixTimeMilliseconds(pin.CreatedUtcMs), tz);
                string tagSuffix = !string.IsNullOrWhiteSpace(pin.Tags) ? $" `{pin.Tags}`" : string.Empty;
                sb.AppendLine($"> **[{localTs:yyyy-MM-dd HH:mm}] {pin.ActiveAppName}** — {pin.Note}{tagSuffix}");
                sb.AppendLine();
            }
        }

        // Group snapshots by cluster (preserving chronological cluster order)
        var groups = snapshots.GroupBy(s => s.ContextClusterId ?? -1L);
        foreach (IGrouping<long, RecallSnapshotRecord> group in groups)
        {
            string heading = group.Key > 0 && clusterById.TryGetValue(group.Key, out ContextClusterSummary? cluster)
                ? cluster.Label
                : "Activity Timeline";

            sb.AppendLine($"## {heading}");
            sb.AppendLine();

            foreach (RecallSnapshotRecord snap in group)
            {
                bool isBrowserOnly = ContextClusterEngine.IsBrowserApp(snap.ActiveAppName);
                if (!options.IncludeDesktopApps && !isBrowserOnly && snap.BrowserTabs.Count == 0)
                {
                    continue;
                }

                DateTimeOffset ts = TimeZoneInfo.ConvertTime(DateTimeOffset.FromUnixTimeMilliseconds(snap.TimestampUtcMs), tz);
                string dwellText = options.IncludeDwellTimes && snap.DwellMs > 0
                    ? $" ({DailyRecapService.FormatDuration(snap.DwellMs)})"
                    : string.Empty;

                if (options.IncludeDesktopApps || !isBrowserOnly)
                {
                    sb.AppendLine($"- **{ts:HH:mm:ss}** `{snap.ActiveAppName}` — {EscapeMarkdownText(snap.ActiveWindowTitle)}{dwellText}");
                }

                if (pinsBySnapshot.TryGetValue(snap.Id, out PinnedMomentRecord[]? snapPins))
                {
                    foreach (PinnedMomentRecord p in snapPins)
                    {
                        sb.AppendLine($"  > **Pinned:** {EscapeMarkdownText(p.Note)}");
                    }
                }

                if (options.IncludeRawUrls && snap.BrowserTabs.Count > 0)
                {
                    foreach (RecallTabEntry tab in snap.BrowserTabs)
                    {
                        string title = EscapeMarkdownText(string.IsNullOrWhiteSpace(tab.Title) ? tab.Domain : tab.Title);
                        string tabDwell = options.IncludeDwellTimes && tab.DwellMs > 0
                            ? $" — {DailyRecapService.FormatDuration(tab.DwellMs)}"
                            : string.Empty;
                        string activeMarker = tab.IsActive ? " *(active)*" : string.Empty;
                        sb.AppendLine($"  - [{title}]({tab.NormalizedUrl}){activeMarker}{tabDwell}");
                    }
                }
            }

            sb.AppendLine();
        }

        return sb.ToString();
    }

    private static string BuildLosslessJson(
        ExportOptions options,
        IReadOnlyList<RecallSnapshotRecord> snapshots,
        IReadOnlyList<ContextClusterSummary> clusters,
        IReadOnlyList<PinnedMomentRecord> pins,
        string scopeDesc)
    {
        var projectedSnapshots = snapshots
            .Where(s => options.IncludeDesktopApps || s.BrowserTabs.Count > 0)
            .Select(s => new
            {
                id = s.Id,
                timestamp_utc = s.TimestampUtcMs,
                active_app_name = options.IncludeDesktopApps ? s.ActiveAppName : null,
                active_window_title = options.IncludeDesktopApps ? s.ActiveWindowTitle : null,
                active_exe_path = options.IncludeDesktopApps ? s.ActiveExePath : null,
                active_doc_path = options.IncludeDesktopApps ? s.ActiveDocPath : null,
                idle_duration_ms = s.IdleDurationMs,
                context_cluster_id = s.ContextClusterId,
                dwell_ms = options.IncludeDwellTimes ? s.DwellMs : (long?)null,
                browser_tabs = options.IncludeRawUrls
                    ? s.BrowserTabs.Select(t => new
                    {
                        window_id = t.WindowId,
                        tab_index = t.TabIndex,
                        url = t.Url,
                        normalized_url = t.NormalizedUrl,
                        title = t.Title,
                        domain = t.Domain,
                        is_active = t.IsActive,
                        dwell_ms = options.IncludeDwellTimes ? t.DwellMs : (long?)null
                    }).ToArray()
                    : Array.Empty<object>()
            })
            .ToArray();

        var doc = new
        {
            schema_version = "2.0",
            exported_at_utc = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
            scope = options.Scope.ToString(),
            scope_description = scopeDesc,
            context_clusters = clusters,
            pinned_moments = pins,
            snapshots = projectedSnapshots
        };

        return JsonSerializer.Serialize(doc, JsonOptions);
    }

    private static string EscapeMarkdownText(string text)
        => string.IsNullOrEmpty(text)
            ? string.Empty
            : text.Replace("[", "\\[").Replace("]", "\\]");
}
