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
    private readonly ExplorerCapture _explorerCapture = new();
    private readonly BrowserBridgeServer _browserBridge = new();
    private readonly Icon? _customAppIcon;
    private readonly NotifyIcon _notifyIcon;
    private readonly ContextMenuStrip _menu;
    private readonly ToolStripMenuItem _restoreMenuItem;
    private readonly ToolStripMenuItem _pauseResumeMenuItem;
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

        _restoreMenuItem = new ToolStripMenuItem("Restore Last Session", null, OnRestoreLastSessionClicked);
        _pauseResumeMenuItem = new ToolStripMenuItem("Pause Auto-Save", null, OnToggleAutoSaveClicked);

        _menu = new ContextMenuStrip();
        _menu.Items.Add("Open Project Rewind", null, (_, _) => ShowMainWindow());
        _menu.Items.Add(_restoreMenuItem);
        _menu.Items.Add("Save Snapshot Now", null, OnSaveSnapshotNowClicked);
        _menu.Items.Add(_pauseResumeMenuItem);
        _menu.Items.Add("Exit", null, (_, _) => ExitApplicationFromUi());
        _menu.Opening += (_, _) => UpdateTrayMenuState();

        _notifyIcon = new NotifyIcon
        {
            Icon = AppIcon,
            Text = "Project Rewind",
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

        BrowserBridge.EnsureNativeMessagingRegistered();
        _browserBridge.Start();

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
        _mainForm.Show();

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
        _settings = SettingsStore.Normalize(updated);
        _settingsStore.Save(_settings);
        ApplyAutoSaveTimerSettings();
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
                SessionRestorer.RestoreAsync(snapshot, _explorerCapture, _browserBridge)).ConfigureAwait(true);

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

    private void UpdateTrayMenuState()
    {
        _restoreMenuItem.Text = _store.HasPendingRestore()
            ? "Restore Last Session (Pre-Restart)"
            : "Restore Last Session";
        _pauseResumeMenuItem.Text = _settings.AutoSaveEnabled
            ? "Pause Auto-Save"
            : "Resume Auto-Save";
    }

    private void OnToggleAutoSaveClicked(object? sender, EventArgs e)
    {
        UpdateSettings(_settings with { AutoSaveEnabled = !_settings.AutoSaveEnabled });
        _mainForm.SyncSettingsFromController();
        _mainForm.SetActionStatus(_settings.AutoSaveEnabled ? "Auto-Save resumed." : "Auto-Save paused.");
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
                if (_isRestoring != 0 || DateTimeOffset.UtcNow < _pauseAutoSaveUntilUtc)
                {
                    return;
                }

                SessionSnapshot snapshot = await CaptureSnapshotAsync(1500, 1000).ConfigureAwait(false);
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
        private readonly TrayAppContext _owner;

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

            base.WndProc(ref m);
        }
    }
}
