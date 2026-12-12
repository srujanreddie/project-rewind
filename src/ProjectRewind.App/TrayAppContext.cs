using System.Diagnostics;
using Microsoft.Win32;

namespace ProjectRewind.App;

internal sealed class TrayAppContext : ApplicationContext
{
    private const string RunRegistryKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string RunValueName = "ProjectRewind";
    private const int ShutdownBudgetMs = 250;

    private readonly SnapshotStore _store = new();
    private readonly SettingsStore _settingsStore = new();
    private readonly SqliteRecallStore _recallStore = new();
    private readonly PrivacyEngine _privacyEngine = new();
    private readonly ExplorerCapture _explorerCapture = new();
    private readonly BrowserBridgeServer _browserBridge = new();
    private readonly TelemetryMonitor _telemetryMonitor;
    private readonly StorageMaintenanceService _storageMaintenance;
    private readonly Icon? _customAppIcon;
    private readonly NotifyIcon _notifyIcon;
    private readonly ContextMenuStrip _menu;
    private readonly ToolStripMenuItem _restoreMenuItem;
    private readonly ToolStripMenuItem _pauseResumeMenuItem;
    private readonly ToolStripMenuItem _pauseTimed15Item;
    private readonly ToolStripMenuItem _pauseTimed60Item;
    private readonly ToolStripMenuItem _startWithWindowsMenuItem;
    private readonly System.Windows.Forms.Timer _autoSaveTimer;
    private readonly ShutdownMonitorWindow _shutdownWindow;
    private readonly EventWaitHandle _activateEvent;
    private readonly RegisteredWaitHandle _activateWaitHandle;
    private readonly MainForm _mainForm;

    private AppSettings _settings;
    private DateTimeOffset? _lastSavedAtUtc;
    private DateTimeOffset? _nextAutoSaveAtUtc;
    private int _isAutoSaving;
    private int _isRestoring;
    private string? _suppressedClipboardHash;
    private DateTimeOffset _suppressedClipboardUntilUtc = DateTimeOffset.MinValue;
    private DateTimeOffset _pauseAutoSaveUntilUtc = DateTimeOffset.MinValue;
    private CapturedBrowserSession? _cachedFirefoxSession;
    private bool _balloonTriggersRestore;
    private bool _savedOnQueryEndSession;
    private bool _isExiting;
    private bool _disposed;

    public TrayAppContext()
    {
        _settings = _settingsStore.Load();
        _customAppIcon = TryLoadAppIcon();

        _recallStore.Initialize();
        _recallStore.MigrateLegacySnapshotsIfEmpty(_store);
        _privacyEngine.LoadRules(_recallStore.ListPrivacyRules());
        _privacyEngine.SetManualPause(!_settings.AutoSaveEnabled);
        _telemetryMonitor = new TelemetryMonitor(_recallStore, _privacyEngine, _browserBridge, () => _settings);
        _storageMaintenance = new StorageMaintenanceService(_recallStore, _store.SnapshotDirectory, () => _settings);

        _restoreMenuItem = new ToolStripMenuItem("Restore Last Session", null, OnRestoreLastSessionClicked);
        _pauseResumeMenuItem = new ToolStripMenuItem("Pause Recording (Ctrl+Shift+P)", null, (_, _) => ToggleManualRecordingPause());
        _pauseTimed15Item = new ToolStripMenuItem("Pause for 15 mins", null, (_, _) => PauseRecordingFor(TimeSpan.FromMinutes(15)));
        _pauseTimed60Item = new ToolStripMenuItem("Pause for 1 hour", null, (_, _) => PauseRecordingFor(TimeSpan.FromHours(1)));
        _startWithWindowsMenuItem = new ToolStripMenuItem("Launch on Windows Startup", null, (_, _) =>
        {
            bool next = !IsStartWithWindowsEnabled();
            SetStartWithWindows(next);
            _mainForm?.SyncSettingsFromController();
        });

        var pauseSubmenu = new ToolStripMenuItem("Recording Controls");
        pauseSubmenu.DropDownItems.Add(_pauseResumeMenuItem);
        pauseSubmenu.DropDownItems.Add(_pauseTimed15Item);
        pauseSubmenu.DropDownItems.Add(_pauseTimed60Item);
        pauseSubmenu.DropDownItems.Add(new ToolStripSeparator());
        pauseSubmenu.DropDownItems.Add("Privacy Rules...", null, (_, _) => ShowPrivacyRulesDialog());

        _menu = new ContextMenuStrip();
        _menu.Items.Add("Open Timeline / Dashboard", null, (_, _) => ShowMainWindow());
        _menu.Items.Add("Pin Current Moment (Ctrl+Shift+M)", null, (_, _) => _ = TriggerQuickPinOverlayAsync());
        _menu.Items.Add(_restoreMenuItem);
        _menu.Items.Add("Save Snapshot Now", null, OnSaveSnapshotNowClicked);
        _menu.Items.Add(pauseSubmenu);
        _menu.Items.Add(_startWithWindowsMenuItem);
        _menu.Items.Add("Exit", null, (_, _) => ExitApplicationFromUi());
        _menu.Opening += (_, _) => UpdateTrayMenuState();

        _notifyIcon = new NotifyIcon
        {
            Icon = AppIcon,
            Text = "Project Rewind — Active",
            ContextMenuStrip = _menu,
            Visible = true
        };
        _notifyIcon.DoubleClick += (_, _) => ShowMainWindow();
        _notifyIcon.BalloonTipClicked += (_, _) =>
        {
            if (_balloonTriggersRestore)
            {
                _balloonTriggersRestore = false;
                OnRestoreLastSessionClicked(this, EventArgs.Empty);
            }
            else
            {
                ShowMainWindow();
            }
        };

        // Top-level hidden NativeWindow (Parent = IntPtr.Zero) — NOT HWND_MESSAGE,
        // because message-only windows do not receive WM_QUERYENDSESSION / WM_ENDSESSION.
        _shutdownWindow = new ShutdownMonitorWindow(this);
        _shutdownWindow.RegisterSystemHooks(_settings.PauseHotkey, _settings.PinHotkey);

        _privacyEngine.StatusChanged += OnRecordingStatusChanged;
        _browserBridge.BrowserActivityReceived += (_, _) => MarshalToUi(() => _telemetryMonitor.NotifyBrowserActivity());
        _browserBridge.PauseToggleRequested += (_, _) => MarshalToUi(ToggleManualRecordingPause);
        _browserBridge.OpenAppRequested += (_, _) => MarshalToUi(ShowMainWindow);
        _browserBridge.PinRequested += OnExtensionPinRequested;
        _browserBridge.PrivacyRulesSyncRequested += OnExtensionPrivacyRulesSyncRequested;

        BrowserBridge.EnsureNativeMessagingRegistered();
        _browserBridge.Start();
        _ = _browserBridge.BroadcastPrivacyRulesAsync(_recallStore.ListPrivacyRules());

        SessionSnapshot? startupSession = _store.PromoteCurrentToPendingRestore();
        if (startupSession is not null)
        {
            _lastSavedAtUtc = startupSession.CapturedAtUtc;
        }
        else if (_store.TryLoad(out SessionSnapshot? existingSnap, out _) && existingSnap is not null)
        {
            _lastSavedAtUtc = existingSnap.CapturedAtUtc;
        }

        _autoSaveTimer = new System.Windows.Forms.Timer();
        _autoSaveTimer.Tick += OnAutoSaveTimerTick;
        ApplyAutoSaveTimerSettings();

        _mainForm = new MainForm(this);
        _telemetryMonitor.SnapshotRecorded += (_, _) =>
        {
            _lastSavedAtUtc = DateTimeOffset.UtcNow;
            MarshalToUi(() => _mainForm.NotifyAutoSaveCompleted());
        };
        _mainForm.Show();
        _telemetryMonitor.Start();

        UpdateTrayTooltip(_privacyEngine.GetStatus());

        _activateEvent = new EventWaitHandle(false, EventResetMode.AutoReset, Program.ActivateEventName);
        _activateWaitHandle = ThreadPool.RegisterWaitForSingleObject(
            _activateEvent,
            (_, _) => MarshalToUi(ShowMainWindow),
            state: null,
            millisecondsTimeOutInterval: -1,
            executeOnlyOnce: false);

        if (startupSession is not null)
        {
            int browserWins = startupSession.Browsers?.Sum(b => b.Windows.Count) ?? 0;
            ShowBalloon(
                $"Pre-restart session ready ({startupSession.Windows.Count} apps, {startupSession.ExplorerWindows.Count} folders, {browserWins} browser windows). Click here to restore.",
                ToolTipIcon.Info,
                triggersRestore: true);
        }
    }

    internal AppSettings CurrentSettings => _settings;

    internal DateTimeOffset? LastSavedAtUtc => _lastSavedAtUtc;

    internal DateTimeOffset? NextAutoSaveAtUtc => _nextAutoSaveAtUtc;

    internal bool IsExiting => _isExiting;

    internal bool HasPendingPreRestartSession() => _store.HasPendingRestore();

    internal IReadOnlyList<string> GetConnectedBrowsers() => _browserBridge.GetConnectedBrowsers();

    internal IReadOnlyList<NamedWorkspace> ListWorkspaces() => _store.ListWorkspaces();

    internal IReadOnlyList<AutoSaveHistoryEntry> ListAutoSaveHistory() => _store.ListAutoSaveHistory();

    internal SessionSnapshot? LoadLatestAutoSaveSnapshot(out bool isPreRestart)
    {
        if (_store.HasPendingRestore() && _store.TryLoadPendingRestore(out SessionSnapshot? pending, out _) && pending is not null)
        {
            isPreRestart = true;
            return pending;
        }

        isPreRestart = false;
        return _store.TryLoad(out SessionSnapshot? latest, out _) ? latest : null;
    }

    internal NamedWorkspace SaveWorkspace(string name, SessionSnapshot snapshot)
        => _store.SaveWorkspace(name, snapshot);

    internal NamedWorkspace? RenameWorkspace(string id, string newName)
        => _store.RenameWorkspace(id, newName);

    internal bool DeleteWorkspace(string id)
        => _store.DeleteWorkspace(id);

    internal void UpdateSettings(AppSettings updated)
    {
        bool hotkeyChanged = !string.Equals(_settings.PauseHotkey, updated.PauseHotkey, StringComparison.OrdinalIgnoreCase) ||
                             !string.Equals(_settings.PinHotkey, updated.PinHotkey, StringComparison.OrdinalIgnoreCase);
        _settings = SettingsStore.Normalize(updated);
        _settingsStore.Save(_settings);
        _privacyEngine.SetManualPause(!_settings.AutoSaveEnabled);
        _telemetryMonitor.ApplySettings(_settings);
        if (hotkeyChanged)
        {
            _shutdownWindow.UpdateHotkeys(_settings.PauseHotkey, _settings.PinHotkey);
        }

        ApplyAutoSaveTimerSettings();
    }

    internal TimelineDayBucket GetTimelineDayBucket(DateOnly localDate)
        => _recallStore.GetTimelineDayBucket(localDate);

    internal IReadOnlyList<DateOnly> GetRecordedDates()
        => _recallStore.GetRecordedDates();

    internal RecallSnapshotRecord? GetRecallSnapshotDetail(long snapshotId)
        => _recallStore.GetSnapshotDetail(snapshotId);

    internal PinnedMomentRecord? GetPinnedMomentForSnapshot(long snapshotId)
        => _recallStore.GetPinnedMomentForSnapshot(snapshotId);

    internal IReadOnlyList<PinnedMomentRecord> ListPinnedMoments(int limit = 200)
        => _recallStore.ListPinnedMoments(limit);

    internal Task<IReadOnlyList<RecallSearchHit>> SearchRecallAsync(
        string? query,
        bool pinnedOnly = false,
        int limit = 60,
        bool clipboardOnly = false)
        => SearchQueryEngine.SearchAsync(_recallStore, query, pinnedOnly, limit, clipboardOnly: clipboardOnly);

    internal void SuppressNextClipboardText(string text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return;
        }

        string normalized = text.Replace("\r\n", "\n").Trim();
        _suppressedClipboardHash = Convert.ToHexString(
            System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(normalized)));
        _suppressedClipboardUntilUtc = DateTimeOffset.UtcNow.AddSeconds(3);
    }

    internal async Task<RestoreSummary> RestoreRecallSnapshotAsync(RecallSnapshotRecord snapshot)
    {
        var apps = new List<WorkspaceDesktopTarget>();
        if (!ContextClusterEngine.IsBrowserApp(snapshot.ActiveAppName) &&
            !string.IsNullOrWhiteSpace(snapshot.ActiveExePath))
        {
            apps.Add(new WorkspaceDesktopTarget(
                snapshot.ActiveAppName,
                snapshot.ActiveExePath,
                snapshot.ActiveWindowTitle,
                snapshot.ActiveDocPath));
        }

        string tsLabel = DateTimeOffset.FromUnixTimeMilliseconds(snapshot.TimestampUtcMs)
            .ToLocalTime()
            .ToString("MMM dd HH:mm");

        var plan = new WorkspaceRestorePlan(snapshot.ActiveWindowTitle, tsLabel, apps, snapshot.BrowserTabs, _settings.LayoutPreset);
        return await RestoreContextClusterAsync(plan).ConfigureAwait(true);
    }

    internal async Task TriggerQuickPinOverlayAsync()
    {
        nint fgHwnd = NativeMethods.GetForegroundWindow();
        ForegroundWindowSample? sample = fgHwnd != 0 ? WindowCapture.TryInspectForegroundWindow(fgHwnd) : null;

        if (sample is not null &&
            _privacyEngine.IsWindowBlocked(sample.AppName, sample.ExePath, sample.WindowTitle, out string? winRule))
        {
            ShowBalloon($"Skipped Pin Moment: active window matches privacy rule ({winRule}).", ToolTipIcon.Warning);
            return;
        }

        IReadOnlyList<CapturedBrowserSession> sessions = await _browserBridge.CaptureBrowsersAsync(800).ConfigureAwait(true);
        (IReadOnlyList<RecallTabEntry> allowedTabs, bool activeBlocked, string? tabRule) =
            _privacyEngine.FilterBrowserTabs(sessions);

        if (activeBlocked)
        {
            ShowBalloon($"Skipped Pin Moment: active tab matches {tabRule ?? "privacy rule"}.", ToolTipIcon.Warning);
            return;
        }

        string appName = sample?.AppName ?? (allowedTabs.Count > 0 ? "browser" : "desktop");
        string winTitle = sample?.WindowTitle ?? (allowedTabs.FirstOrDefault(t => t.IsActive)?.Title ?? "Workspace");
        string summary = allowedTabs.Count > 0
            ? $"{appName} · {allowedTabs.Count} tab(s)"
            : $"{appName} — {winTitle}";

        using var overlay = new PinMomentOverlayForm(summary, (note, tags) =>
        {
            long nowMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            long snapId = _recallStore.RecordSnapshotOrIncrementDwell(
                nowMs,
                appName,
                winTitle,
                sample?.ExePath,
                sample?.DocPath,
                idleDurationMs: 0,
                allowedTabs,
                elapsedDwellMs: 0,
                breakDeduplicationChain: true);

            _recallStore.AddPinnedMoment(snapId, nowMs, note, tags);
            _lastSavedAtUtc = DateTimeOffset.UtcNow;
            _mainForm.NotifyAutoSaveCompleted();
            _mainForm.SetActionStatus($"Pinned moment: {note}");
            ShowBalloon($"Pinned Moment saved: {note}", ToolTipIcon.Info);
        });

        overlay.ShowDialog();
    }

    internal RecordingStatusInfo GetRecordingStatus() => _privacyEngine.GetStatus();

    internal void ToggleManualRecordingPause()
    {
        RecordingStatusInfo next = _privacyEngine.ToggleManualPause();
        bool enabled = next.State != RecordingState.ManuallyPaused;
        if (_settings.AutoSaveEnabled != enabled)
        {
            _settings = _settings with { AutoSaveEnabled = enabled };
            _settingsStore.Save(_settings);
            ApplyAutoSaveTimerSettings();
        }

        _mainForm.SyncSettingsFromController();
        _mainForm.SetActionStatus(next.State == RecordingState.ManuallyPaused
            ? "Recording paused manually."
            : "Recording resumed.");
    }

    internal void PauseRecordingFor(TimeSpan duration)
    {
        RecordingStatusInfo next = _privacyEngine.SetManualPause(true, duration);
        if (_settings.AutoSaveEnabled)
        {
            _settings = _settings with { AutoSaveEnabled = false };
            _settingsStore.Save(_settings);
            ApplyAutoSaveTimerSettings();
        }

        _mainForm.SyncSettingsFromController();
        string label = duration.TotalMinutes >= 60 ? "1 hour" : $"{(int)duration.TotalMinutes} mins";
        _mainForm.SetActionStatus($"Recording paused for {label}.");
        ShowBalloon($"Recording paused for {label} (manual pause overrides auto-resume).", ToolTipIcon.Info);
    }

    internal IReadOnlyList<ContextClusterSummary> ListContextClusters(int limit = 100)
        => _recallStore.ListContextClusters(limit);

    internal ContextClusterDetail? GetContextClusterDetail(long clusterId)
        => _recallStore.GetContextClusterDetail(clusterId);

    internal async Task<RestoreSummary> RestoreContextClusterAsync(WorkspaceRestorePlan plan)
    {
        if (Interlocked.CompareExchange(ref _isRestoring, 1, 0) != 0)
        {
            return new RestoreSummary(true, 0, 0, 0, 0, 0);
        }

        try
        {
            RestoreSummary summary = await Task.Run(() =>
                SessionRestorer.RestoreWorkspacePlanAsync(plan, _browserBridge)).ConfigureAwait(true);

            _pauseAutoSaveUntilUtc = DateTimeOffset.UtcNow.AddSeconds(30);
            ApplyAutoSaveTimerSettings();
            return summary;
        }
        finally
        {
            Interlocked.Exchange(ref _isRestoring, 0);
        }
    }

    internal void ShowPrivacyRulesDialog()
    {
        using var form = new PrivacyRulesForm(_recallStore, () =>
        {
            IReadOnlyList<PrivacyRule> updated = _recallStore.ListPrivacyRules();
            _privacyEngine.LoadRules(updated);
            _ = _browserBridge.BroadcastPrivacyRulesAsync(updated);
            _telemetryMonitor.NotifyBrowserActivity();
        });
        form.ShowDialog(_mainForm);
    }

    internal IReadOnlyList<PrivacyRule> ListPrivacyRules() => _recallStore.ListPrivacyRules();

    internal PrivacyRule AddOrEnablePrivacyRule(string ruleType, string pattern)
    {
        PrivacyRule added = _recallStore.AddOrEnablePrivacyRule(ruleType, pattern);
        IReadOnlyList<PrivacyRule> updated = _recallStore.ListPrivacyRules();
        _privacyEngine.LoadRules(updated);
        _ = _browserBridge.BroadcastPrivacyRulesAsync(updated);
        _telemetryMonitor.NotifyBrowserActivity();
        return added;
    }

    internal bool SetPrivacyRuleEnabled(long id, bool enabled)
    {
        bool ok = _recallStore.SetPrivacyRuleEnabled(id, enabled);
        IReadOnlyList<PrivacyRule> updated = _recallStore.ListPrivacyRules();
        _privacyEngine.LoadRules(updated);
        _ = _browserBridge.BroadcastPrivacyRulesAsync(updated);
        return ok;
    }

    internal bool DeletePrivacyRule(long id)
    {
        bool ok = _recallStore.DeletePrivacyRule(id);
        IReadOnlyList<PrivacyRule> updated = _recallStore.ListPrivacyRules();
        _privacyEngine.LoadRules(updated);
        _ = _browserBridge.BroadcastPrivacyRulesAsync(updated);
        return ok;
    }

    internal DailyRecapReport BuildDailyRecap(DateOnly localDate)
        => DailyRecapService.BuildAndCacheRecap(_recallStore, localDate);

    internal string GenerateExportContent(ExportOptions options)
        => ExportService.GenerateExportContent(_recallStore, options);

    internal Task<StorageMaintenanceReport> RunStorageMaintenanceAsync()
        => _storageMaintenance.RunMaintenanceAsync();

    internal string DataDirectory => _store.SnapshotDirectory;

    internal long GetDataDirectorySizeBytes()
        => StorageMaintenanceService.ComputeDirectorySizeBytes(_store.SnapshotDirectory);

    internal async Task<PinnedMomentRecord?> PinCurrentMomentWithNoteAsync(string note, string? tags)
    {
        string safeNote = string.IsNullOrWhiteSpace(note) ? "Pinned Moment" : note.Trim();
        nint fgHwnd = NativeMethods.GetForegroundWindow();
        ForegroundWindowSample? sample = fgHwnd != 0 ? WindowCapture.TryInspectForegroundWindow(fgHwnd) : null;

        if (sample is not null &&
            _privacyEngine.IsWindowBlocked(sample.AppName, sample.ExePath, sample.WindowTitle, out _))
        {
            return null;
        }

        IReadOnlyList<CapturedBrowserSession> sessions = await _browserBridge.CaptureBrowsersAsync(800).ConfigureAwait(true);
        (IReadOnlyList<RecallTabEntry> allowedTabs, bool activeBlocked, _) =
            _privacyEngine.FilterBrowserTabs(sessions);
        if (activeBlocked)
        {
            return null;
        }

        string appName = sample?.AppName ?? (allowedTabs.Count > 0 ? "browser" : "desktop");
        string winTitle = sample?.WindowTitle ?? (allowedTabs.FirstOrDefault(t => t.IsActive)?.Title ?? "Workspace");
        long nowMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        long snapId = _recallStore.RecordSnapshotOrIncrementDwell(
            nowMs,
            appName,
            winTitle,
            sample?.ExePath,
            sample?.DocPath,
            idleDurationMs: 0,
            allowedTabs,
            elapsedDwellMs: 0,
            breakDeduplicationChain: true);

        long pinId = _recallStore.AddPinnedMoment(snapId, nowMs, safeNote, string.IsNullOrWhiteSpace(tags) ? null : tags.Trim());
        _lastSavedAtUtc = DateTimeOffset.UtcNow;
        _mainForm.NotifyAutoSaveCompleted();
        _mainForm.SetActionStatus($"Pinned moment: {safeNote}");
        return new PinnedMomentRecord(pinId, snapId, nowMs, safeNote, tags, nowMs, appName, winTitle);
    }

    private void OnExtensionPinRequested(object? sender, BrowserBridgeServer.V2PinRequestArgs args)
    {
        if (args.Session is null)
        {
            return;
        }

        (IReadOnlyList<RecallTabEntry> allowedTabs, bool activeBlocked, _) = _privacyEngine.FilterBrowserTabs([args.Session]);
        if (activeBlocked || allowedTabs.Count == 0)
        {
            return;
        }

        string activeDomain = allowedTabs.FirstOrDefault(t => t.IsActive)?.Domain ?? allowedTabs[0].Domain;
        string appName = $"{args.Session.Browser}.exe";
        long snapId = _recallStore.RecordSnapshotOrIncrementDwell(
            args.TimestampUtcMs,
            appName,
            allowedTabs.FirstOrDefault(t => t.IsActive)?.Title ?? activeDomain,
            activeExePath: null,
            activeDocPath: null,
            idleDurationMs: 0,
            allowedTabs,
            elapsedDwellMs: 0,
            breakDeduplicationChain: true);

        _recallStore.AddPinnedMoment(snapId, args.TimestampUtcMs, args.Note, args.Tags);
        MarshalToUi(() =>
        {
            _mainForm.NotifyAutoSaveCompleted();
            _mainForm.SetActionStatus($"Pinned moment: {args.Note}");
            ShowBalloon($"Pinned moment saved: {args.Note}", ToolTipIcon.Info);
        });
    }

    private void OnExtensionPrivacyRulesSyncRequested(object? sender, IReadOnlyList<PrivacyRule> incomingExtRules)
    {
        try
        {
            IReadOnlyList<PrivacyRule> existing = _recallStore.ListPrivacyRules();
            foreach (PrivacyRule rule in existing)
            {
                if (!string.Equals(rule.RuleType, PrivacyRuleTypes.AppExe, StringComparison.OrdinalIgnoreCase))
                {
                    _recallStore.DeletePrivacyRule(rule.Id);
                }
            }

            foreach (PrivacyRule ext in incomingExtRules)
            {
                if (!string.Equals(ext.RuleType, PrivacyRuleTypes.AppExe, StringComparison.OrdinalIgnoreCase) &&
                    PrivacyEngine.TryValidateRule(ext.RuleType, ext.Pattern, out _))
                {
                    PrivacyRule added = _recallStore.AddOrEnablePrivacyRule(ext.RuleType, ext.Pattern);
                    if (!ext.IsEnabled)
                    {
                        _recallStore.SetPrivacyRuleEnabled(added.Id, false);
                    }
                }
            }

            IReadOnlyList<PrivacyRule> merged = _recallStore.ListPrivacyRules();
            _privacyEngine.LoadRules(merged);
            _ = _browserBridge.BroadcastPrivacyRulesAsync(merged);
            MarshalToUi(() => _telemetryMonitor.NotifyBrowserActivity());
        }
        catch
        {
            // Ignore malformed sync payload cleanly.
        }
    }

    internal static bool TryParseHotkey(string? hotkeyText, out uint modifiers, out uint virtualKey)
    {
        modifiers = NativeMethods.ModNoRepeat;
        virtualKey = 0;

        if (string.IsNullOrWhiteSpace(hotkeyText))
        {
            return false;
        }

        string[] parts = hotkeyText.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        foreach (string rawPart in parts)
        {
            if (rawPart.Equals("Ctrl", StringComparison.OrdinalIgnoreCase) ||
                rawPart.Equals("Control", StringComparison.OrdinalIgnoreCase))
            {
                modifiers |= NativeMethods.ModControl;
            }
            else if (rawPart.Equals("Shift", StringComparison.OrdinalIgnoreCase))
            {
                modifiers |= NativeMethods.ModShift;
            }
            else if (rawPart.Equals("Alt", StringComparison.OrdinalIgnoreCase))
            {
                modifiers |= NativeMethods.ModAlt;
            }
            else if (rawPart.Equals("Win", StringComparison.OrdinalIgnoreCase) ||
                     rawPart.Equals("Windows", StringComparison.OrdinalIgnoreCase))
            {
                modifiers |= NativeMethods.ModWin;
            }
            else if (Enum.TryParse<Keys>(rawPart, ignoreCase: true, out Keys key) && key != Keys.None)
            {
                virtualKey = (uint)(key & Keys.KeyCode);
            }
            else
            {
                return false;
            }
        }

        return virtualKey != 0;
    }

    internal async Task<SessionSnapshot> CaptureLivePreviewAsync()
        => await Task.Run(() => CaptureSnapshotAsync(1500, 1500)).ConfigureAwait(true);

    internal async Task<SessionSnapshot> SaveSnapshotNowAsync()
    {
        SessionSnapshot snapshot = await Task.Run(async () =>
        {
            SessionSnapshot captured = await CaptureSnapshotAsync(1500, 1500).ConfigureAwait(false);
            _store.SaveIfChanged(captured, force: true);
            _store.ClearPendingRestore();
            return captured;
        }).ConfigureAwait(true);

        _lastSavedAtUtc = snapshot.CapturedAtUtc;
        _pauseAutoSaveUntilUtc = DateTimeOffset.UtcNow.AddSeconds(Math.Max(15, _settings.AutoSaveIntervalSeconds));
        ApplyAutoSaveTimerSettings();
        return snapshot;
    }

    internal async Task<RestoreSummary> RestoreSnapshotAsync(SessionSnapshot snapshot, bool clearPendingRestore)
    {
        if (Interlocked.CompareExchange(ref _isRestoring, 1, 0) != 0)
        {
            return new RestoreSummary(true, 0, 0, 0, 0, 0);
        }

        try
        {
            RestoreSummary summary = await Task.Run(() =>
                SessionRestorer.RestoreAsync(snapshot, _explorerCapture, _browserBridge, _settings.LayoutPreset)).ConfigureAwait(true);

            if (clearPendingRestore)
            {
                _store.ClearPendingRestore();
            }

            _pauseAutoSaveUntilUtc = DateTimeOffset.UtcNow.AddSeconds(30);
            ApplyAutoSaveTimerSettings();
            return summary;
        }
        finally
        {
            Interlocked.Exchange(ref _isRestoring, 0);
        }
    }

    internal void ShowMainWindow()
    {
        if (_disposed || _mainForm.IsDisposed)
        {
            return;
        }

        if (!_mainForm.Visible)
        {
            _mainForm.Show();
        }

        if (_mainForm.WindowState == FormWindowState.Minimized)
        {
            _mainForm.WindowState = FormWindowState.Normal;
        }

        _mainForm.Activate();
        _mainForm.BringToFront();
    }

    internal void ShowTrayInfo(string message) => ShowBalloon(message, ToolTipIcon.Info);

    internal void OpenDataFolder()
    {
        try
        {
            Directory.CreateDirectory(_store.SnapshotDirectory);
            string args = File.Exists(_store.SnapshotPath)
                ? $"/select,\"{_store.SnapshotPath}\""
                : $"\"{_store.SnapshotDirectory}\"";

            Process.Start(new ProcessStartInfo("explorer.exe", args) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            ShowBalloon($"Could not open data folder: {ex.Message}", ToolTipIcon.Error);
        }
    }

    internal void ShowBrowserExtensionSetup()
    {
        IReadOnlyList<string> connected = _browserBridge.GetConnectedBrowsers();
        if (connected.Count > 0)
        {
            MessageBox.Show(
                _mainForm,
                $"Browser extension is active for: {string.Join(", ", connected)}.\nTabs and scroll positions are captured automatically.",
                "Project Rewind — Browser Bridge",
                MessageBoxButtons.OK,
                MessageBoxIcon.Information);
            return;
        }

        string? extensionDir = FindExtensionDirectory();
        if (!string.IsNullOrWhiteSpace(extensionDir))
        {
            try
            {
                Clipboard.SetText(extensionDir);
            }
            catch
            {
                // Ignore clipboard lock cleanly.
            }
        }

        string pathLine = !string.IsNullOrWhiteSpace(extensionDir)
            ? $"Extension folder copied to clipboard:\n{extensionDir}\n\n"
            : "Locate the 'ProjectRewind.Extension' folder from the Project Rewind directory.\n\n";

        MessageBox.Show(
            _mainForm,
            pathLine +
            "To capture exact tabs and scroll positions in Chrome, Edge, Brave, or Vivaldi:\n" +
            "1. Open chrome://extensions (or edge://extensions / brave://extensions)\n" +
            "2. Turn ON Developer mode\n" +
            "3. Click 'Load unpacked' and paste the folder path above.\n\n" +
            "Note: Without the extension, Chromium browsers automatically fall back to --restore-last-session and Firefox tabs are read automatically.",
            "Project Rewind — Browser Extension Setup",
            MessageBoxButtons.OK,
            MessageBoxIcon.Information);
    }

    internal bool IsStartWithWindowsEnabled()
    {
        try
        {
            using RegistryKey? key = Registry.CurrentUser.OpenSubKey(RunRegistryKeyPath, writable: false);
            return key?.GetValue(RunValueName) is string val && !string.IsNullOrWhiteSpace(val);
        }
        catch
        {
            return false;
        }
    }

    internal void SetStartWithWindows(bool enable)
    {
        try
        {
            using RegistryKey? key = Registry.CurrentUser.CreateSubKey(RunRegistryKeyPath, writable: true);
            if (key is null)
            {
                ShowBalloon("Could not open HKCU Run registry key.", ToolTipIcon.Error);
                return;
            }

            if (enable)
            {
                string? exePath = Environment.ProcessPath;
                if (string.IsNullOrWhiteSpace(exePath))
                {
                    ShowBalloon("Could not determine executable path for startup registration.", ToolTipIcon.Error);
                    return;
                }

                key.SetValue(RunValueName, $"\"{exePath}\"", RegistryValueKind.String);
            }
            else
            {
                key.DeleteValue(RunValueName, throwOnMissingValue: false);
            }
        }
        catch (Exception ex)
        {
            ShowBalloon($"Failed to update startup setting: {ex.Message}", ToolTipIcon.Error);
        }
    }

    internal void ExitApplicationFromUi()
    {
        if (_isExiting)
        {
            return;
        }

        _isExiting = true;
        CleanupResources();
        ExitThread();
    }

    private void ApplyAutoSaveTimerSettings()
    {
        _autoSaveTimer.Stop();
        if (!_settings.AutoSaveEnabled)
        {
            _nextAutoSaveAtUtc = null;
            return;
        }

        int intervalMs = Math.Clamp(_settings.AutoSaveIntervalSeconds, 10, 300) * 1000;
        _autoSaveTimer.Interval = intervalMs;
        _nextAutoSaveAtUtc = DateTimeOffset.UtcNow.AddMilliseconds(intervalMs);
        _autoSaveTimer.Start();
    }

    internal void ShowDailyRecapDialog(DateOnly initialDate, Action<long> onJumpToCluster)
    {
        using var form = new DailyRecapForm(
            _recallStore,
            initialDate,
            onJumpToCluster,
            exportDate => ShowExportModalDialog(exportDate, null, null, ExportScopeKind.DateRange));
        form.ShowDialog(_mainForm);
    }

    internal void ShowExportModalDialog(
        DateOnly initialDate,
        long? activeClusterId,
        IReadOnlyList<long>? searchSnapshotIds,
        ExportScopeKind defaultScope)
    {
        using var form = new ExportModalForm(
            _recallStore,
            initialDate,
            activeClusterId,
            searchSnapshotIds,
            defaultScope);
        form.ShowDialog(_mainForm);
    }

    internal void ShowStorageSettingsDialog()
    {
        using var form = new StorageSettingsForm(
            _settings,
            _store.SnapshotDirectory,
            () => _storageMaintenance.RunMaintenanceAsync());

        if (form.ShowDialog(_mainForm) == DialogResult.OK)
        {
            UpdateSettings(form.BuildUpdatedSettings());
            _mainForm.SyncSettingsFromController();
            _mainForm.SetActionStatus("Updated storage cap and retention settings.");
        }
    }

    private void UpdateTrayMenuState()
    {
        _restoreMenuItem.Text = _store.HasPendingRestore()
            ? "Restore Last Session (Pre-Restart)"
            : "Restore Last Session";

        RecordingStatusInfo status = _privacyEngine.GetStatus();
        _pauseResumeMenuItem.Text = status.State == RecordingState.ManuallyPaused
            ? $"Resume Recording ({_settings.PauseHotkey})"
            : $"Pause Recording ({_settings.PauseHotkey})";

        _startWithWindowsMenuItem.Checked = IsStartWithWindowsEnabled();
    }

    private void OnRecordingStatusChanged(object? sender, RecordingStatusInfo status)
    {
        _ = _browserBridge.BroadcastPauseStateAsync(status);

        if (status.State == RecordingState.Active && !_settings.AutoSaveEnabled)
        {
            _settings = _settings with { AutoSaveEnabled = true };
            _settingsStore.Save(_settings);
            MarshalToUi(ApplyAutoSaveTimerSettings);
        }

        MarshalToUi(() =>
        {
            UpdateTrayTooltip(status);
            _mainForm.SyncSettingsFromController();
        });
    }

    private void UpdateTrayTooltip(RecordingStatusInfo status)
    {
        if (_disposed)
        {
            return;
        }

        string text = status.State switch
        {
            RecordingState.AutoPaused => string.IsNullOrWhiteSpace(status.Reason)
                ? "Project Rewind — Auto-Paused (Privacy Rule)"
                : $"Project Rewind — Auto-Paused ({status.Reason})",
            RecordingState.ManuallyPaused => status.ManualPauseUntilUtc is DateTimeOffset until
                ? $"Project Rewind — Paused until {until.ToLocalTime():HH:mm}"
                : "Project Rewind — Paused",
            _ => "Project Rewind — Active"
        };

        _notifyIcon.Text = text.Length <= 63 ? text : text[..63];
    }

    private void OnSessionLockChanged(bool isLocked)
        => MarshalToUi(() => _telemetryMonitor.OnSessionLockChanged(isLocked));

    private void OnGlobalPauseHotkeyPressed()
        => MarshalToUi(ToggleManualRecordingPause);

    private void OnGlobalPinHotkeyPressed()
        => MarshalToUi(() => _ = TriggerQuickPinOverlayAsync());

    private void OnClipboardUpdated()
    {
        if (_disposed || _isExiting)
        {
            return;
        }

        if (_privacyEngine.GetStatus().State != RecordingState.Active)
        {
            return;
        }

        try
        {
            if (Clipboard.ContainsData("ExcludeClipboardContentFromMonitorProcessing") ||
                (Clipboard.TryGetData<byte[]>("CanIncludeInClipboardHistory", out byte[]? flag) &&
                 flag is { Length: > 0 } && flag[0] == 0))
            {
                return;
            }

            if (!Clipboard.ContainsText())
            {
                return;
            }

            string rawText = Clipboard.GetText();
            if (string.IsNullOrWhiteSpace(rawText))
            {
                return;
            }

            // Skip self-initiated copies (e.g. copying a snippet back from Session Preview).
            string normalized = rawText.Replace("\r\n", "\n").Trim();
            string rawHash = Convert.ToHexString(
                System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(normalized)));
            if (_suppressedClipboardHash is not null &&
                DateTimeOffset.UtcNow <= _suppressedClipboardUntilUtc &&
                string.Equals(_suppressedClipboardHash, rawHash, StringComparison.Ordinal))
            {
                return;
            }

            nint ownerHwnd = NativeMethods.GetClipboardOwner();
            (string AppName, string? ExePath, string WindowTitle, bool IsOwnProcess)? ownerInfo =
                WindowCapture.TryInspectClipboardOwnerWindow(ownerHwnd);
            if (ownerInfo is { IsOwnProcess: true })
            {
                return;
            }

            if (ownerInfo is { } owner &&
                _privacyEngine.IsWindowBlocked(owner.AppName, owner.ExePath, owner.WindowTitle, out _))
            {
                return;
            }

            ForegroundWindowSample? fgSample = WindowCapture.TryInspectForegroundWindow(NativeMethods.GetForegroundWindow());
            if (fgSample is not null &&
                _privacyEngine.IsWindowBlocked(fgSample.AppName, fgSample.ExePath, fgSample.WindowTitle, out _))
            {
                return;
            }

            ClipboardFilterResult filtered = _privacyEngine.FilterClipboardText(rawText);
            if (!filtered.ShouldStore)
            {
                return;
            }

            string appName = fgSample?.AppName ?? ownerInfo?.AppName ?? "Unknown";
            string? exePath = fgSample?.ExePath ?? ownerInfo?.ExePath;
            string windowTitle = fgSample?.WindowTitle ?? ownerInfo?.WindowTitle ?? appName;
            string? docPath = fgSample?.DocPath;
            long nowMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            (IReadOnlyList<RecallTabEntry> allowedTabs, bool activeTabBlocked, _) =
                _privacyEngine.FilterBrowserTabs(_browserBridge.GetCachedBrowserSessions());

            if (activeTabBlocked)
            {
                return;
            }

            _ = Task.Run(() =>
            {
                long clipId = _recallStore.RecordClipboardSnippet(
                    nowMs,
                    filtered.Kind,
                    appName,
                    windowTitle,
                    exePath,
                    docPath,
                    filtered.Content,
                    filtered.RedactedCount,
                    allowedTabs);
                if (clipId > 0)
                {
                    _lastSavedAtUtc = DateTimeOffset.UtcNow;
                    MarshalToUi(() => _mainForm.NotifyAutoSaveCompleted());
                }
            });
        }
        catch
        {
            // Clipboard may be temporarily locked by another process; ignore safely.
        }
    }

    private async void OnSaveSnapshotNowClicked(object? sender, EventArgs e)
    {
        try
        {
            SessionSnapshot snapshot = await SaveSnapshotNowAsync();
            _mainForm.NotifyAutoSaveCompleted();
            int browserWindowCount = snapshot.Browsers?.Sum(b => b.Windows.Count) ?? 0;
            ShowBalloon(
                $"Saved {snapshot.Windows.Count} app(s), {snapshot.ExplorerWindows.Count} folder(s), and {browserWindowCount} browser window(s).",
                ToolTipIcon.Info);
        }
        catch (Exception ex)
        {
            ShowBalloon($"Failed to save snapshot: {ex.Message}", ToolTipIcon.Error);
        }
    }

    private async void OnRestoreLastSessionClicked(object? sender, EventArgs e)
    {
        try
        {
            SessionSnapshot? snapshot = LoadLatestAutoSaveSnapshot(out bool isPreRestart);
            if (snapshot is null)
            {
                ShowBalloon("No saved snapshot found yet.", ToolTipIcon.Info);
                return;
            }

            RestoreSummary summary = await RestoreSnapshotAsync(snapshot, isPreRestart);
            _mainForm.NotifyAutoSaveCompleted();

            string msg = $"Restored {summary.AppsRestored} app(s), {summary.ExplorerRestored} folder(s), and {summary.BrowserWindowsRestored} browser window(s).";
            _mainForm.SetActionStatus(msg);
            ShowBalloon(msg, ToolTipIcon.Info);
        }
        catch (Exception ex)
        {
            ShowBalloon($"Restore failed: {ex.Message}", ToolTipIcon.Error);
        }
    }

    private async void OnAutoSaveTimerTick(object? sender, EventArgs e)
    {
        if (_settings.AutoSaveEnabled)
        {
            _nextAutoSaveAtUtc = DateTimeOffset.UtcNow.AddMilliseconds(_autoSaveTimer.Interval);
        }

        if (_disposed ||
            !_settings.AutoSaveEnabled ||
            _privacyEngine.GetStatus().State != RecordingState.Active ||
            _isRestoring != 0 ||
            DateTimeOffset.UtcNow < _pauseAutoSaveUntilUtc ||
            Interlocked.CompareExchange(ref _isAutoSaving, 1, 0) != 0)
        {
            return;
        }

        try
        {
            bool saved = false;
            DateTimeOffset capturedAt = DateTimeOffset.UtcNow;

            await Task.Run(async () =>
            {
                if (_isRestoring != 0 ||
                    DateTimeOffset.UtcNow < _pauseAutoSaveUntilUtc ||
                    _privacyEngine.GetStatus().State != RecordingState.Active)
                {
                    return;
                }

                SessionSnapshot snapshot = await CaptureSnapshotAsync(1500, 1000).ConfigureAwait(false);
                if (_privacyEngine.GetStatus().State != RecordingState.Active)
                {
                    return;
                }

                if (SnapshotStore.IsSnapshotEmpty(snapshot) && _store.HasSnapshotFile())
                {
                    return;
                }

                capturedAt = snapshot.CapturedAtUtc;
                saved = _store.SaveIfChanged(snapshot);
            });

            if (saved)
            {
                _lastSavedAtUtc = capturedAt;
                MarshalToUi(() => _mainForm.NotifyAutoSaveCompleted());
            }
        }
        catch
        {
            // Never crash or disturb the user on silent background timer ticks.
        }
        finally
        {
            Interlocked.Exchange(ref _isAutoSaving, 0);
        }
    }

    private SessionSnapshot CaptureSnapshotForShutdown(int explorerTimeoutMs)
    {
        List<CapturedWindow> windows = WindowCapture.CaptureWindows(
            _browserBridge.IsBrowserConnected,
            resolveExternalAppState: true,
            allowDiskRecentScan: false);
        IReadOnlyList<CapturedExplorerWindow> explorers = _explorerCapture.CaptureExplorerWindows(explorerTimeoutMs);
        var browsers = _browserBridge.GetCachedBrowserSessions().ToList();

        CapturedBrowserSession? cachedFirefox = Volatile.Read(ref _cachedFirefoxSession);
        if (cachedFirefox is not null &&
            cachedFirefox.Windows.Count > 0 &&
            RemoveRawFirefoxWindows(windows))
        {
            browsers.Add(cachedFirefox);
        }

        return new SessionSnapshot(
            DateTimeOffset.UtcNow,
            windows,
            explorers,
            browsers.Count > 0 ? browsers : null);
    }

    private async Task<SessionSnapshot> CaptureSnapshotAsync(int explorerTimeoutMs, int browserTimeoutMs)
    {
        Task<IReadOnlyList<CapturedBrowserSession>> browserTask = _browserBridge.CaptureBrowsersAsync(browserTimeoutMs);
        IReadOnlyList<CapturedBrowserSession> bridgeBrowsers = await browserTask.ConfigureAwait(false);
        HashSet<string> capturedBrowsers = bridgeBrowsers
            .Where(b => b.Windows.Count > 0)
            .Select(b => b.Browser)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        List<CapturedWindow> windows = WindowCapture.CaptureWindows(
            browser => _browserBridge.IsBrowserConnected(browser) || capturedBrowsers.Contains(browser),
            resolveExternalAppState: true,
            allowDiskRecentScan: true);

        var browsers = bridgeBrowsers.ToList();
        if (HasFirefoxWindow(windows))
        {
            CapturedBrowserSession? firefoxSession = FirefoxSessionReader.TryCaptureFromProfiles();
            if (firefoxSession is not null && firefoxSession.Windows.Count > 0)
            {
                Volatile.Write(ref _cachedFirefoxSession, firefoxSession);
                RemoveRawFirefoxWindows(windows);
                browsers.Add(firefoxSession);
            }
        }
        else
        {
            Volatile.Write(ref _cachedFirefoxSession, null);
        }

        IReadOnlyList<CapturedExplorerWindow> explorers = _explorerCapture.CaptureExplorerWindows(explorerTimeoutMs);
        return new SessionSnapshot(
            DateTimeOffset.UtcNow,
            windows,
            explorers,
            browsers.Count > 0 ? browsers : null);
    }

    private static bool HasFirefoxWindow(IReadOnlyList<CapturedWindow> windows)
        => windows.Any(w => string.Equals(Path.GetFileName(w.ExecutablePath), "firefox.exe", StringComparison.OrdinalIgnoreCase));

    private static bool RemoveRawFirefoxWindows(List<CapturedWindow> windows)
        => windows.RemoveAll(w => string.Equals(Path.GetFileName(w.ExecutablePath), "firefox.exe", StringComparison.OrdinalIgnoreCase)) > 0;

    private static string? FindExtensionDirectory()
    {
        string? processDir = Path.GetDirectoryName(Environment.ProcessPath);
        string[] roots = new[] { processDir, AppContext.BaseDirectory, Environment.CurrentDirectory }
            .Where(r => !string.IsNullOrWhiteSpace(r))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray()!;

        foreach (string root in roots)
        {
            var dir = new DirectoryInfo(root);
            for (int i = 0; i < 6 && dir is not null; i++)
            {
                string candidate = Path.Combine(dir.FullName, "ProjectRewind.Extension");
                if (File.Exists(Path.Combine(candidate, "manifest.json")))
                {
                    return candidate;
                }

                dir = dir.Parent;
            }
        }

        return null;
    }

    private void HandleQueryEndSession()
    {
        HandleBoundedEndSessionSave();
        _savedOnQueryEndSession = true;
    }

    private void HandleEndSession(bool sessionEnding)
    {
        if (!sessionEnding)
        {
            _savedOnQueryEndSession = false;
            return;
        }

        if (!_savedOnQueryEndSession)
        {
            HandleBoundedEndSessionSave();
        }

        _isExiting = true;
        CleanupResources();
        ExitThread();
    }

    private void HandleBoundedEndSessionSave()
    {
        var budget = Stopwatch.StartNew();
        try
        {
            int explorerWait = Math.Min(100, Math.Max(1, ShutdownBudgetMs - (int)budget.ElapsedMilliseconds));
            SessionSnapshot snapshot = CaptureSnapshotForShutdown(explorerWait);

            if (SnapshotStore.IsSnapshotEmpty(snapshot) && _store.HasSnapshotFile())
            {
                return;
            }

            int remainingSaveMs = Math.Max(0, ShutdownBudgetMs - (int)budget.ElapsedMilliseconds);
            _ = _store.TrySaveWithTimeout(snapshot, remainingSaveMs);
        }
        catch
        {
            // Never block Windows shutdown.
        }
    }

    private void MarshalToUi(Action action)
    {
        if (_disposed || _mainForm.IsDisposed || !_mainForm.IsHandleCreated)
        {
            return;
        }

        try
        {
            _mainForm.BeginInvoke(action);
        }
        catch
        {
            // Ignore shutdown races cleanly.
        }
    }

    private void ShowBalloon(string text, ToolTipIcon icon, bool triggersRestore = false)
    {
        if (_disposed)
        {
            return;
        }

        _balloonTriggersRestore = triggersRestore;
        _notifyIcon.ShowBalloonTip(4000, "Project Rewind", text, icon);
    }

    private void CleanupResources()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _isExiting = true;
        _autoSaveTimer.Stop();
        _autoSaveTimer.Dispose();
        _activateWaitHandle.Unregister(null);
        _activateEvent.Dispose();
        _notifyIcon.Visible = false;
        _notifyIcon.Dispose();
        _menu.Dispose();
        if (!_mainForm.IsDisposed)
        {
            _mainForm.Close();
            _mainForm.Dispose();
        }
        _shutdownWindow.DestroyHandle();
        _storageMaintenance.Dispose();
        _telemetryMonitor.Dispose();
        _explorerCapture.Dispose();
        _browserBridge.Dispose();
        _customAppIcon?.Dispose();
    }

    internal Icon AppIcon => _customAppIcon ?? SystemIcons.Application;

    private static Icon? TryLoadAppIcon()
    {
        try
        {
            string? exePath = Environment.ProcessPath;
            return !string.IsNullOrWhiteSpace(exePath) && File.Exists(exePath)
                ? Icon.ExtractAssociatedIcon(exePath)
                : null;
        }
        catch
        {
            return null;
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            CleanupResources();
        }

        base.Dispose(disposing);
    }

    private sealed class ShutdownMonitorWindow : NativeWindow
    {
        private const int PauseHotkeyId = 0x1001;
        private const int PinHotkeyId = 0x1002;
        private readonly TrayAppContext _owner;
        private bool _wtsRegistered;
        private bool _clipboardListenerRegistered;
        private bool _pauseHotkeyRegistered;
        private bool _pinHotkeyRegistered;

        public ShutdownMonitorWindow(TrayAppContext owner)
        {
            _owner = owner;
            CreateHandle(new CreateParams
            {
                Caption = "ProjectRewindShutdownMonitor",
                Parent = 0,
                Style = NativeMethods.WsPopup,
                ExStyle = unchecked((int)(NativeMethods.WsExToolWindow | NativeMethods.WsExNoActivate)),
                X = 0,
                Y = 0,
                Width = 0,
                Height = 0
            });
        }

        internal void RegisterSystemHooks(string pauseHotkey, string pinHotkey)
        {
            if (Handle == 0)
            {
                return;
            }

            if (!_wtsRegistered)
            {
                _wtsRegistered = NativeMethods.WTSRegisterSessionNotification(Handle, NativeMethods.WtsNotifyForThisSession);
            }

            if (!_clipboardListenerRegistered)
            {
                _clipboardListenerRegistered = NativeMethods.AddClipboardFormatListener(Handle);
            }

            UpdateHotkeys(pauseHotkey, pinHotkey);
        }

        internal void UpdateHotkeys(string pauseHotkey, string pinHotkey)
        {
            if (Handle == 0)
            {
                return;
            }

            if (_pauseHotkeyRegistered)
            {
                NativeMethods.UnregisterHotKey(Handle, PauseHotkeyId);
                _pauseHotkeyRegistered = false;
            }

            if (_pinHotkeyRegistered)
            {
                NativeMethods.UnregisterHotKey(Handle, PinHotkeyId);
                _pinHotkeyRegistered = false;
            }

            if (TryParseHotkey(pauseHotkey, out uint pauseMods, out uint pauseVk))
            {
                _pauseHotkeyRegistered = NativeMethods.RegisterHotKey(Handle, PauseHotkeyId, pauseMods, pauseVk);
            }

            if (TryParseHotkey(pinHotkey, out uint pinMods, out uint pinVk))
            {
                _pinHotkeyRegistered = NativeMethods.RegisterHotKey(Handle, PinHotkeyId, pinMods, pinVk);
            }
        }

        public override void DestroyHandle()
        {
            if (Handle != 0)
            {
                if (_pauseHotkeyRegistered)
                {
                    NativeMethods.UnregisterHotKey(Handle, PauseHotkeyId);
                    _pauseHotkeyRegistered = false;
                }

                if (_pinHotkeyRegistered)
                {
                    NativeMethods.UnregisterHotKey(Handle, PinHotkeyId);
                    _pinHotkeyRegistered = false;
                }

                if (_wtsRegistered)
                {
                    NativeMethods.WTSUnRegisterSessionNotification(Handle);
                    _wtsRegistered = false;
                }

                if (_clipboardListenerRegistered)
                {
                    NativeMethods.RemoveClipboardFormatListener(Handle);
                    _clipboardListenerRegistered = false;
                }
            }

            base.DestroyHandle();
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == NativeMethods.WmQueryEndSession)
            {
                _owner.HandleQueryEndSession();
                m.Result = 1;
                return;
            }

            if (m.Msg == NativeMethods.WmEndSession)
            {
                _owner.HandleEndSession(m.WParam != 0);
                m.Result = 0;
                return;
            }

            if (m.Msg == NativeMethods.WmWtsSessionChange)
            {
                int reason = m.WParam.ToInt32();
                if (reason == NativeMethods.WtsSessionLock)
                {
                    _owner.OnSessionLockChanged(true);
                }
                else if (reason == NativeMethods.WtsSessionUnlock)
                {
                    _owner.OnSessionLockChanged(false);
                }

                m.Result = 0;
                return;
            }

            if (m.Msg == NativeMethods.WmClipboardUpdate)
            {
                _owner.OnClipboardUpdated();
                m.Result = 0;
                return;
            }

            if (m.Msg == NativeMethods.WmHotKey)
            {
                int hotkeyId = m.WParam.ToInt32();
                if (hotkeyId == PauseHotkeyId)
                {
                    _owner.OnGlobalPauseHotkeyPressed();
                    m.Result = 0;
                    return;
                }

                if (hotkeyId == PinHotkeyId)
                {
                    _owner.OnGlobalPinHotkeyPressed();
                    m.Result = 0;
                    return;
                }
            }

            base.WndProc(ref m);
        }
    }
}
