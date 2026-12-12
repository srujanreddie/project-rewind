using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Web.WebView2.Core;

namespace ProjectRewind.App;

internal sealed class WebUiBridge
{
    internal const string VirtualHostName = "app.projectrewind.local";
    private const string ResourcePrefix = "ProjectRewind.WebUi.";

    internal static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    private readonly TrayAppContext _controller;
    private readonly IWin32Window _ownerWindow;

    public WebUiBridge(TrayAppContext controller, IWin32Window ownerWindow)
    {
        _controller = controller;
        _ownerWindow = ownerWindow;
    }

    internal static string EnsureExtractedWebUi()
    {
        Assembly asm = typeof(WebUiBridge).Assembly;
        string stamp = asm.ManifestModule.ModuleVersionId.ToString("N")[..12];
        string rootDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "ProjectRewind",
            "web-ui");
        string targetDir = Path.Combine(rootDir, stamp);

        if (Directory.Exists(targetDir) && File.Exists(Path.Combine(targetDir, "index.html")))
        {
            return targetDir;
        }

        Directory.CreateDirectory(targetDir);

        foreach (string resName in asm.GetManifestResourceNames())
        {
            if (!resName.StartsWith(ResourcePrefix, StringComparison.Ordinal))
            {
                continue;
            }

            string rel = resName[ResourcePrefix.Length..]
                .Replace('\\', Path.DirectorySeparatorChar)
                .Replace('/', Path.DirectorySeparatorChar);

            string destPath = Path.Combine(targetDir, rel);
            string? parent = Path.GetDirectoryName(destPath);
            if (!string.IsNullOrWhiteSpace(parent))
            {
                Directory.CreateDirectory(parent);
            }

            using Stream? src = asm.GetManifestResourceStream(resName);
            if (src is null)
            {
                continue;
            }

            using FileStream dst = File.Create(destPath);
            src.CopyTo(dst);
        }

        try
        {
            foreach (string oldDir in Directory.GetDirectories(rootDir))
            {
                if (!string.Equals(oldDir, targetDir, StringComparison.OrdinalIgnoreCase))
                {
                    Directory.Delete(oldDir, recursive: true);
                }
            }
        }
        catch
        {
            // Non-fatal stale folder cleanup.
        }

        return targetDir;
    }

    internal async Task HandleWebMessageAsync(CoreWebView2 coreWebView, string rawJson)
    {
        string requestId = string.Empty;
        try
        {
            using JsonDocument doc = JsonDocument.Parse(rawJson);
            JsonElement root = doc.RootElement;
            requestId = root.TryGetProperty("id", out JsonElement idProp) ? idProp.GetString() ?? string.Empty : string.Empty;
            string method = root.TryGetProperty("method", out JsonElement mProp) ? mProp.GetString() ?? string.Empty : string.Empty;
            JsonElement args = root.TryGetProperty("params", out JsonElement pProp) ? pProp : default;

            object? result = await DispatchAsync(method, args).ConfigureAwait(true);
            SendResponse(coreWebView, requestId, ok: true, data: result, error: null);
        }
        catch (Exception ex)
        {
            if (!string.IsNullOrEmpty(requestId))
            {
                SendResponse(coreWebView, requestId, ok: false, data: null, error: ex.Message);
            }
        }
    }

    internal void PushEvent(CoreWebView2 coreWebView, string eventName, object? payload)
    {
        try
        {
            string json = JsonSerializer.Serialize(new { type = eventName, payload }, JsonOptions);
            coreWebView.PostWebMessageAsJson(json);
        }
        catch
        {
            // Ignore when WebView is shutting down.
        }
    }

    internal object BuildStateSnapshot()
    {
        RecordingStatusInfo recStatus = _controller.GetRecordingStatus();
        SessionSnapshot? latestAutoSave = _controller.LoadLatestAutoSaveSnapshot(out bool isPreRestart);
        DateOnly today = DateOnly.FromDateTime(DateTime.Now);

        return new
        {
            settings = new
            {
                _controller.CurrentSettings.AutoSaveEnabled,
                _controller.CurrentSettings.AutoSaveIntervalSeconds,
                _controller.CurrentSettings.MinimizeToTrayOnClose,
                _controller.CurrentSettings.DwellDebounceSeconds,
                _controller.CurrentSettings.IdleTimeoutSeconds,
                _controller.CurrentSettings.PauseHotkey,
                _controller.CurrentSettings.PinHotkey,
                _controller.CurrentSettings.MaxStorageCapMb,
                _controller.CurrentSettings.RetentionDays,
                _controller.CurrentSettings.PrunePinnedMoments,
                layoutPreset = (int)_controller.CurrentSettings.LayoutPreset,
                startWithWindows = _controller.IsStartWithWindowsEnabled()
            },
            recordingStatus = new
            {
                state = recStatus.WireStatus,
                recStatus.Reason,
                recStatus.ManualPauseUntilUtc
            },
            connectedBrowsers = _controller.GetConnectedBrowsers(),
            lastSavedAtUtc = _controller.LastSavedAtUtc,
            nextAutoSaveAtUtc = _controller.NextAutoSaveAtUtc,
            hasPendingRestore = isPreRestart,
            latestAutoSave,
            workspaces = _controller.ListWorkspaces(),
            autoSaveHistory = _controller.ListAutoSaveHistory(),
            clusters = _controller.ListContextClusters(100),
            recordedDates = _controller.GetRecordedDates().Select(d => d.ToString("yyyy-MM-dd")).ToArray(),
            todayBucket = _controller.GetTimelineDayBucket(today),
            todayRecap = _controller.BuildDailyRecap(today),
            privacyRules = _controller.ListPrivacyRules(),
            dataDirectory = _controller.DataDirectory,
            dataDirectorySizeBytes = _controller.GetDataDirectorySizeBytes(),
            isFullScreen = _ownerWindow is MainForm mf && mf.IsFullScreen
        };
    }

    private async Task<object?> DispatchAsync(string method, JsonElement args)
    {
        switch (method)
        {
            case "getState":
                return BuildStateSnapshot();

            case "saveSnapshotNow":
            {
                SessionSnapshot saved = await _controller.SaveSnapshotNowAsync().ConfigureAwait(true);
                return new { saved, state = BuildStateSnapshot() };
            }

            case "captureLivePreview":
                return await _controller.CaptureLivePreviewAsync().ConfigureAwait(true);

            case "togglePause":
                _controller.ToggleManualRecordingPause();
                return BuildStateSnapshot();

            case "pauseFor":
            {
                int minutes = GetInt(args, "minutes", 15);
                _controller.PauseRecordingFor(TimeSpan.FromMinutes(Math.Clamp(minutes, 1, 240)));
                return BuildStateSnapshot();
            }

            case "pinMoment":
            {
                string? note = GetString(args, "note");
                string? tags = GetString(args, "tags");
                if (!string.IsNullOrWhiteSpace(note))
                {
                    PinnedMomentRecord? pin = await _controller.PinCurrentMomentWithNoteAsync(note, tags).ConfigureAwait(true);
                    return new { pin, state = BuildStateSnapshot() };
                }

                await _controller.TriggerQuickPinOverlayAsync().ConfigureAwait(true);
                return new { state = BuildStateSnapshot() };
            }

            case "updateSettings":
            {
                AppSettings cur = _controller.CurrentSettings;
                AppSettings updated = cur with
                {
                    AutoSaveEnabled = GetBool(args, "autoSaveEnabled", cur.AutoSaveEnabled),
                    AutoSaveIntervalSeconds = GetInt(args, "autoSaveIntervalSeconds", cur.AutoSaveIntervalSeconds),
                    MinimizeToTrayOnClose = GetBool(args, "minimizeToTrayOnClose", cur.MinimizeToTrayOnClose),
                    DwellDebounceSeconds = GetInt(args, "dwellDebounceSeconds", cur.DwellDebounceSeconds),
                    IdleTimeoutSeconds = GetInt(args, "idleTimeoutSeconds", cur.IdleTimeoutSeconds),
                    MaxStorageCapMb = GetInt(args, "maxStorageCapMb", cur.MaxStorageCapMb),
                    RetentionDays = GetInt(args, "retentionDays", cur.RetentionDays),
                    PrunePinnedMoments = GetBool(args, "prunePinnedMoments", cur.PrunePinnedMoments),
                    LayoutPreset = (RestoreLayoutPreset)Math.Clamp(
                        GetInt(args, "layoutPreset", (int)cur.LayoutPreset),
                        0,
                        4)
                };
                _controller.UpdateSettings(updated);
                if (TryGetBool(args, "startWithWindows", out bool startWithWindows))
                {
                    _controller.SetStartWithWindows(startWithWindows);
                }

                return BuildStateSnapshot();
            }

            case "getTimelineDay":
            {
                DateOnly date = ParseDateOrToday(GetString(args, "date"));
                return _controller.GetTimelineDayBucket(date);
            }

            case "getSnapshotDetail":
            {
                long id = GetLong(args, "snapshotId", 0);
                RecallSnapshotRecord? snapshot = _controller.GetRecallSnapshotDetail(id);
                PinnedMomentRecord? pin = snapshot is not null ? _controller.GetPinnedMomentForSnapshot(id) : null;
                return new { snapshot, pin };
            }

            case "getClusterDetail":
            {
                long clusterId = GetLong(args, "clusterId", 0);
                return _controller.GetContextClusterDetail(clusterId);
            }

            case "searchRecall":
            {
                string? query = GetString(args, "query");
                bool pinnedOnly = GetBool(args, "pinnedOnly", false);
                bool clipboardOnly = GetBool(args, "clipboardOnly", false);
                int limit = GetInt(args, "limit", 100);
                return await _controller.SearchRecallAsync(query, pinnedOnly, limit, clipboardOnly).ConfigureAwait(true);
            }

            case "restoreSnapshot":
            {
                SessionSnapshot? snapshot = args.ValueKind == JsonValueKind.Object &&
                                            args.TryGetProperty("snapshot", out JsonElement snapEl)
                    ? JsonSerializer.Deserialize<SessionSnapshot>(snapEl.GetRawText(), JsonOptions)
                    : null;
                if (snapshot is null)
                {
                    throw new ArgumentException("Snapshot payload is required.");
                }

                bool clearPending = GetBool(args, "clearPending", false);
                return await _controller.RestoreSnapshotAsync(snapshot, clearPending).ConfigureAwait(true);
            }

            case "restoreLatestAutoSave":
            {
                SessionSnapshot? snap = _controller.LoadLatestAutoSaveSnapshot(out bool isPreRestart);
                if (snap is null || SnapshotStore.IsSnapshotEmpty(snap))
                {
                    return new RestoreSummary(false, 0, 0, 0, 0, 0, 0, "No saved snapshot found.");
                }

                return await _controller.RestoreSnapshotAsync(snap, isPreRestart).ConfigureAwait(true);
            }

            case "restoreRecallSnapshot":
            {
                long snapshotId = GetLong(args, "snapshotId", 0);
                RecallSnapshotRecord? snap = _controller.GetRecallSnapshotDetail(snapshotId);
                if (snap is null)
                {
                    return new RestoreSummary(false, 0, 0, 0, 0, 0, 0, "Snapshot not found.");
                }

                return await _controller.RestoreRecallSnapshotAsync(snap).ConfigureAwait(true);
            }

            case "restoreCluster":
            {
                long clusterId = GetLong(args, "clusterId", 0);
                ContextClusterDetail? detail = _controller.GetContextClusterDetail(clusterId);
                if (detail is null)
                {
                    return new RestoreSummary(false, 0, 0, 0, 0, 0, 0, "Context cluster not found.");
                }

                WorkspaceRestorePlan plan = SessionRestorer.BuildWorkspaceRestorePlan(detail) with
                {
                    LayoutPreset = (RestoreLayoutPreset)Math.Clamp(
                        GetInt(args, "layoutPreset", (int)_controller.CurrentSettings.LayoutPreset),
                        0,
                        4)
                };

                return await _controller.RestoreContextClusterAsync(plan).ConfigureAwait(true);
            }

            case "saveWorkspace":
            {
                string name = (GetString(args, "name") ?? string.Empty).Trim();
                if (string.IsNullOrWhiteSpace(name))
                {
                    throw new ArgumentException("Workspace name is required.");
                }

                SessionSnapshot snapshot = await _controller.CaptureLivePreviewAsync().ConfigureAwait(true);
                NamedWorkspace saved = _controller.SaveWorkspace(name, snapshot);
                return new { saved, state = BuildStateSnapshot() };
            }

            case "renameWorkspace":
            {
                string id = GetString(args, "id") ?? string.Empty;
                string newName = GetString(args, "newName") ?? string.Empty;
                NamedWorkspace? renamed = _controller.RenameWorkspace(id, newName);
                return new { renamed, state = BuildStateSnapshot() };
            }

            case "deleteWorkspace":
            {
                string id = GetString(args, "id") ?? string.Empty;
                bool deleted = _controller.DeleteWorkspace(id);
                return new { deleted, state = BuildStateSnapshot() };
            }

            case "copyClipboardSnippet":
            {
                string text = GetString(args, "text") ?? string.Empty;
                if (!string.IsNullOrEmpty(text))
                {
                    _controller.SuppressNextClipboardText(text);
                    Clipboard.SetText(text);
                }

                return new { ok = true };
            }

            case "getDailyRecap":
            {
                DateOnly date = ParseDateOrToday(GetString(args, "date"));
                return _controller.BuildDailyRecap(date);
            }

            case "addPrivacyRule":
            {
                string ruleType = GetString(args, "ruleType") ?? PrivacyRuleTypes.DomainRegex;
                string pattern = GetString(args, "pattern") ?? string.Empty;
                PrivacyRule rule = _controller.AddOrEnablePrivacyRule(ruleType, pattern);
                return new { rule, state = BuildStateSnapshot() };
            }

            case "togglePrivacyRule":
            {
                long id = GetLong(args, "id", 0);
                bool enabled = GetBool(args, "enabled", true);
                _controller.SetPrivacyRuleEnabled(id, enabled);
                return BuildStateSnapshot();
            }

            case "deletePrivacyRule":
            {
                long id = GetLong(args, "id", 0);
                _controller.DeletePrivacyRule(id);
                return BuildStateSnapshot();
            }

            case "exportRecall":
            {
                DateOnly startDate = ParseDateOrToday(GetString(args, "startDate"));
                DateOnly endDate = ParseDateOrToday(GetString(args, "endDate"));
                string formatRaw = (GetString(args, "format") ?? "markdown").ToLowerInvariant();
                ExportFormatKind format = formatRaw == "json" ? ExportFormatKind.Json : ExportFormatKind.Markdown;
                string scopeRaw = (GetString(args, "scope") ?? "daterange").ToLowerInvariant();
                ExportScopeKind scope = scopeRaw switch
                {
                    "cluster" => ExportScopeKind.ContextCluster,
                    "pinned" => ExportScopeKind.PinnedMoments,
                    _ => ExportScopeKind.DateRange
                };
                long? clusterId = args.ValueKind == JsonValueKind.Object && args.TryGetProperty("clusterId", out JsonElement cid) && cid.ValueKind == JsonValueKind.Number
                    ? cid.GetInt64()
                    : null;

                var options = new ExportOptions(
                    scope,
                    format,
                    startDate,
                    endDate,
                    clusterId,
                    IncludeRawUrls: GetBool(args, "includeRawUrls", true),
                    IncludeDwellTimes: GetBool(args, "includeDwellTimes", true),
                    IncludeDesktopApps: GetBool(args, "includeDesktopApps", true));

                string content = _controller.GenerateExportContent(options);
                string ext = format == ExportFormatKind.Json ? "json" : "md";
                using var sfd = new SaveFileDialog
                {
                    Filter = format == ExportFormatKind.Json ? "JSON Files (*.json)|*.json" : "Markdown Files (*.md)|*.md",
                    FileName = $"ProjectRewind_{startDate:yyyy-MM-dd}.{ext}",
                    Title = "Save Workflow Export"
                };

                if (sfd.ShowDialog(_ownerWindow) == DialogResult.OK && !string.IsNullOrWhiteSpace(sfd.FileName))
                {
                    File.WriteAllText(sfd.FileName, content);
                    return new { savedPath = sfd.FileName };
                }

                return new { savedPath = (string?)null };
            }

            case "runStorageCleanup":
            {
                StorageMaintenanceReport report = await _controller.RunStorageMaintenanceAsync().ConfigureAwait(true);
                return new { report, state = BuildStateSnapshot() };
            }

            case "openDataFolder":
                _controller.OpenDataFolder();
                return new { ok = true };

            case "showBrowserExtensionSetup":
                _controller.ShowBrowserExtensionSetup();
                return new { ok = true };

            case "toggleFullScreen":
            {
                bool active = _ownerWindow is MainForm mf && mf.ToggleFullScreen();
                return new { isFullScreen = active, state = BuildStateSnapshot() };
            }

            case "setFullScreen":
            {
                bool enable = GetBool(args, "enabled", true);
                bool active = _ownerWindow is MainForm mf && mf.SetFullScreen(enable);
                return new { isFullScreen = active, state = BuildStateSnapshot() };
            }

            default:
                throw new InvalidOperationException($"Unknown bridge method '{method}'.");
        }
    }

    private static void SendResponse(CoreWebView2 coreWebView, string id, bool ok, object? data, string? error)
    {
        string json = JsonSerializer.Serialize(new { id, ok, data, error }, JsonOptions);
        coreWebView.PostWebMessageAsJson(json);
    }

    private static DateOnly ParseDateOrToday(string? raw)
        => !string.IsNullOrWhiteSpace(raw) && DateOnly.TryParse(raw, out DateOnly parsed)
            ? parsed
            : DateOnly.FromDateTime(DateTime.Now);

    private static string? GetString(JsonElement obj, string prop)
        => obj.ValueKind == JsonValueKind.Object && obj.TryGetProperty(prop, out JsonElement el) && el.ValueKind == JsonValueKind.String
            ? el.GetString()
            : null;

    private static int GetInt(JsonElement obj, string prop, int fallback)
        => obj.ValueKind == JsonValueKind.Object && obj.TryGetProperty(prop, out JsonElement el) && el.TryGetInt32(out int v)
            ? v
            : fallback;

    private static long GetLong(JsonElement obj, string prop, long fallback)
        => obj.ValueKind == JsonValueKind.Object && obj.TryGetProperty(prop, out JsonElement el) && el.TryGetInt64(out long v)
            ? v
            : fallback;

    private static bool GetBool(JsonElement obj, string prop, bool fallback)
        => TryGetBool(obj, prop, out bool v) ? v : fallback;

    private static bool TryGetBool(JsonElement obj, string prop, out bool value)
    {
        if (obj.ValueKind == JsonValueKind.Object &&
            obj.TryGetProperty(prop, out JsonElement el) &&
            (el.ValueKind == JsonValueKind.True || el.ValueKind == JsonValueKind.False))
        {
            value = el.GetBoolean();
            return true;
        }

        value = false;
        return false;
    }
}
