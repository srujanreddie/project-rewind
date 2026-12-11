using System.Text.Json;

namespace ProjectRewind.App;

internal static class DailyRecapService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true
    };

    internal static DailyRecapReport BuildAndCacheRecap(
        SqliteRecallStore store,
        DateOnly localDate,
        TimeZoneInfo? timeZone = null)
    {
        TimeZoneInfo tz = timeZone ?? TimeZoneInfo.Local;
        DateTime localStart = localDate.ToDateTime(TimeOnly.MinValue, DateTimeKind.Unspecified);
        DateTime localEnd = localDate.AddDays(1).ToDateTime(TimeOnly.MinValue, DateTimeKind.Unspecified);
        long startUtcMs = new DateTimeOffset(localStart, tz.GetUtcOffset(localStart)).ToUnixTimeMilliseconds();
        long endUtcMs = new DateTimeOffset(localEnd, tz.GetUtcOffset(localEnd)).ToUnixTimeMilliseconds() - 1;

        IReadOnlyList<RecallSnapshotRecord> snapshots = store.QuerySnapshotsInRange(startUtcMs, endUtcMs);
        IReadOnlyList<ContextClusterSummary> clusters = store.ListContextClustersInRange(startUtcMs, endUtcMs);
        IReadOnlyList<PinnedMomentRecord> pins = store.ListPinnedMomentsInRange(startUtcMs, endUtcMs);

        long totalActiveMs = 0;
        var appMetrics = new Dictionary<string, (long DwellMs, int Count)>(StringComparer.OrdinalIgnoreCase);
        var domainMetrics = new Dictionary<string, (long DwellMs, int Count)>(StringComparer.OrdinalIgnoreCase);
        var pageMetrics = new Dictionary<string, (string Title, long DwellMs, int Visits, string Url)>(StringComparer.OrdinalIgnoreCase);

        foreach (RecallSnapshotRecord snap in snapshots)
        {
            long snapDwell = snap.DwellMs > 0 ? snap.DwellMs : 3000;
            totalActiveMs += snapDwell;

            string app = string.IsNullOrWhiteSpace(snap.ActiveAppName) ? "Unknown" : snap.ActiveAppName;
            (long existingDwell, int existingCount) = appMetrics.GetValueOrDefault(app);
            appMetrics[app] = (existingDwell + snapDwell, existingCount + 1);

            foreach (RecallTabEntry tab in snap.BrowserTabs)
            {
                if (string.IsNullOrWhiteSpace(tab.Domain))
                {
                    continue;
                }

                long tabDwell = tab.DwellMs > 0 ? tab.DwellMs : (tab.IsActive ? snapDwell : 0);
                (long dDwell, int dCount) = domainMetrics.GetValueOrDefault(tab.Domain);
                domainMetrics[tab.Domain] = (dDwell + tabDwell, dCount + (tab.IsActive ? 1 : 0));

                if (tab.IsActive || tab.DwellMs > 0)
                {
                    string pageTitle = string.IsNullOrWhiteSpace(tab.Title) ? tab.NormalizedUrl : tab.Title;
                    (string _, long pDwell, int pVisits, string _) = pageMetrics.GetValueOrDefault(tab.NormalizedUrl);
                    pageMetrics[tab.NormalizedUrl] = (pageTitle, pDwell + tabDwell, pVisits + 1, tab.NormalizedUrl);
                }
            }
        }

        DailyMetricItem[] topApps = appMetrics
            .OrderByDescending(k => k.Value.DwellMs)
            .ThenByDescending(k => k.Value.Count)
            .Take(10)
            .Select(k => new DailyMetricItem(k.Key, k.Value.DwellMs, k.Value.Count))
            .ToArray();

        DailyMetricItem[] topDomains = domainMetrics
            .OrderByDescending(k => k.Value.DwellMs)
            .ThenByDescending(k => k.Value.Count)
            .Take(10)
            .Select(k => new DailyMetricItem(k.Key, k.Value.DwellMs, k.Value.Count))
            .ToArray();

        DailyMetricItem[] keyPages = pageMetrics.Values
            .OrderByDescending(p => p.DwellMs + p.Visits * 15_000L)
            .ThenByDescending(p => p.Visits)
            .Take(12)
            .Select(p => new DailyMetricItem(p.Title, p.DwellMs, p.Visits, p.Url))
            .ToArray();

        var report = new DailyRecapReport(
            localDate,
            totalActiveMs,
            topDomains,
            topApps,
            clusters,
            keyPages,
            pins);

        string json = JsonSerializer.Serialize(report, JsonOptions);
        store.SaveDailyRecapCache(localDate, totalActiveMs, json);
        return report;
    }

    internal static DailyRecapReport? TryLoadCachedRecap(SqliteRecallStore store, DateOnly localDate)
    {
        (long UpdatedUtcMs, long TotalActiveMs, string MetricsJson)? cached = store.TryLoadDailyRecapCache(localDate);
        if (cached is null)
        {
            return null;
        }

        try
        {
            return JsonSerializer.Deserialize<DailyRecapReport>(cached.Value.MetricsJson, JsonOptions);
        }
        catch
        {
            return null;
        }
    }

    internal static string FormatDuration(long ms)
    {
        if (ms <= 0)
        {
            return "0m";
        }

        TimeSpan ts = TimeSpan.FromMilliseconds(ms);
        if (ts.TotalHours >= 1.0)
        {
            return $"{(int)ts.TotalHours}h {ts.Minutes:D2}m";
        }

        if (ts.TotalMinutes >= 1.0)
        {
            return $"{(int)ts.TotalMinutes}m {ts.Seconds:D2}s";
        }

        return $"{Math.Max(1, ts.Seconds)}s";
    }
}
