using System.Diagnostics;
using Microsoft.Win32;

namespace ProjectRewind.App;

internal sealed class TrayAppContext : ApplicationContext
{
    private const string RunRegistryKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string RunValueName = "ProjectRewind";
    private const int AutoSaveIntervalMs = 20_000;
    private const int ShutdownBudgetMs = 250;

    private readonly SnapshotStore _store = new();
    private readonly ExplorerCapture _explorerCapture = new();
    private readonly BrowserBridgeServer _browserBridge = new();
    private readonly NotifyIcon _notifyIcon;
    private readonly ContextMenuStrip _menu;
    private readonly ToolStripMenuItem _startWithWindowsItem;
    private readonly System.Windows.Forms.Timer _autoSaveTimer;
    private readonly ShutdownMonitorWindow _shutdownWindow;

    private int _isAutoSaving;
    private int _isRestoring;
    private DateTimeOffset _pauseAutoSaveUntilUtc = DateTimeOffset.MinValue;
    private bool _savedOnQueryEndSession;
    private bool _disposed;

    public TrayAppContext()
    {
        _startWithWindowsItem = new ToolStripMenuItem("Start with Windows", null, OnToggleStartWithWindows)
        {
            Checked = IsStartWithWindowsEnabled()
        };

        _menu = new ContextMenuStrip();
        _menu.Items.Add("Save Snapshot Now", null, OnSaveSnapshotNowClicked);
        _menu.Items.Add("Restore Last Session", null, OnRestoreLastSessionClicked);
        _menu.Items.Add("Open Snapshot Folder", null, OnOpenSnapshotFolderClicked);
        _menu.Items.Add(_startWithWindowsItem);
        _menu.Items.Add("Exit", null, OnExitClicked);
        _menu.Opening += (_, _) => _startWithWindowsItem.Checked = IsStartWithWindowsEnabled();

        _notifyIcon = new NotifyIcon
        {
            Icon = SystemIcons.Application,
            Text = "Project Rewind",
            ContextMenuStrip = _menu,
            Visible = true
        };

        // Top-level hidden NativeWindow (Parent = IntPtr.Zero) — NOT HWND_MESSAGE,
        // because message-only windows do not receive WM_QUERYENDSESSION / WM_ENDSESSION.
        _shutdownWindow = new ShutdownMonitorWindow(this);

        BrowserBridge.EnsureNativeMessagingRegistered();
        _browserBridge.Start();

        _autoSaveTimer = new System.Windows.Forms.Timer
        {
            Interval = AutoSaveIntervalMs
        };
        _autoSaveTimer.Tick += OnAutoSaveTimerTick;
        _autoSaveTimer.Start();
    }

    private SessionSnapshot CaptureSnapshotForShutdown(int explorerTimeoutMs)
    {
        List<CapturedWindow> windows = WindowCapture.CaptureWindows(_browserBridge.IsBrowserConnected);
        IReadOnlyList<CapturedExplorerWindow> explorers = _explorerCapture.CaptureExplorerWindows(explorerTimeoutMs);
        IReadOnlyList<CapturedBrowserSession> browsers = _browserBridge.GetCachedBrowserSessions();
        return new SessionSnapshot(
            DateTimeOffset.UtcNow,
            windows,
            explorers,
            browsers.Count > 0 ? browsers : null);
    }

    private async Task<SessionSnapshot> CaptureSnapshotAsync(int explorerTimeoutMs, int browserTimeoutMs)
    {
        Task<IReadOnlyList<CapturedBrowserSession>> browserTask = _browserBridge.CaptureBrowsersAsync(browserTimeoutMs);
        IReadOnlyList<CapturedBrowserSession> browsers = await browserTask.ConfigureAwait(false);
        HashSet<string> capturedBrowsers = browsers
            .Where(b => b.Windows.Count > 0)
            .Select(b => b.Browser)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        List<CapturedWindow> windows = WindowCapture.CaptureWindows(
            browser => _browserBridge.IsBrowserConnected(browser) || capturedBrowsers.Contains(browser));
        IReadOnlyList<CapturedExplorerWindow> explorers = _explorerCapture.CaptureExplorerWindows(explorerTimeoutMs);
        return new SessionSnapshot(
            DateTimeOffset.UtcNow,
            windows,
            explorers,
            browsers.Count > 0 ? browsers : null);
    }

    private static bool IsSnapshotEmpty(SessionSnapshot snapshot)
        => snapshot.Windows.Count == 0 &&
           snapshot.ExplorerWindows.Count == 0 &&
           (snapshot.Browsers is null || snapshot.Browsers.Count == 0);

    private async void OnAutoSaveTimerTick(object? sender, EventArgs e)
    {
        if (_disposed ||
            _isRestoring != 0 ||
            DateTimeOffset.UtcNow < _pauseAutoSaveUntilUtc ||
            Interlocked.CompareExchange(ref _isAutoSaving, 1, 0) != 0)
        {
            return;
        }

        try
        {
            await Task.Run(async () =>
            {
                if (_isRestoring != 0 || DateTimeOffset.UtcNow < _pauseAutoSaveUntilUtc)
                {
                    return;
                }

                SessionSnapshot snapshot = await CaptureSnapshotAsync(1500, 1000).ConfigureAwait(false);
                // Do not wipe a non-empty saved session on logon if no windows are open yet.
                if (IsSnapshotEmpty(snapshot) && _store.HasSnapshotFile())
                {
                    return;
                }

                _ = _store.SaveIfChanged(snapshot);
            });
        }
        catch
        {
            // Never show balloon tips or crash on silent 20s background timer.
        }
        finally
        {
            Interlocked.Exchange(ref _isAutoSaving, 0);
        }
    }

    private async void OnSaveSnapshotNowClicked(object? sender, EventArgs e)
    {
        try
        {
            SessionSnapshot snapshot = await Task.Run(async () =>
            {
                SessionSnapshot captured = await CaptureSnapshotAsync(1500, 1500).ConfigureAwait(false);
                _store.SaveIfChanged(captured, force: true);
                return captured;
            });

            _pauseAutoSaveUntilUtc = DateTimeOffset.UtcNow.AddSeconds(60);
            _autoSaveTimer.Stop();
            _autoSaveTimer.Start();

            int browserWindowCount = snapshot.Browsers?.Sum(b => b.Windows.Count) ?? 0;
            ShowBalloon(
                $"Saved {snapshot.Windows.Count} app(s), {snapshot.ExplorerWindows.Count} Explorer folder(s), and {browserWindowCount} browser window(s).",
                ToolTipIcon.Info);
        }
        catch (Exception ex)
        {
            ShowBalloon($"Failed to save snapshot: {ex.Message}", ToolTipIcon.Error);
        }
    }

    private async void OnRestoreLastSessionClicked(object? sender, EventArgs e)
    {
        if (Interlocked.CompareExchange(ref _isRestoring, 1, 0) != 0)
        {
            return;
        }

        try
        {
            if (!_store.TryLoad(out SessionSnapshot? snapshot, out string? error) || snapshot is null)
            {
                if (!_store.HasSnapshotFile())
                {
                    ShowBalloon("No saved snapshot found yet.", ToolTipIcon.Info);
                }
                else
                {
                    ShowBalloon($"Could not load snapshot: {error ?? "Invalid or corrupted file."}", ToolTipIcon.Error);
                }

                return;
            }

            RestoreSummary summary = await Task.Run(() =>
                SessionRestorer.RestoreAsync(snapshot, _explorerCapture, _browserBridge));

            string msg = $"Restored {summary.AppsRestored} app(s), {summary.ExplorerRestored} Explorer folder(s), and {summary.BrowserWindowsRestored} browser window(s).";
            int skippedTotal = summary.AlreadyRunningSkipped + summary.MissingOrFailedSkipped + summary.RepositionSkippedOrElevated;
            if (skippedTotal > 0)
            {
                msg += $" Skipped: {summary.AlreadyRunningSkipped} running, {summary.MissingOrFailedSkipped} missing/failed, {summary.RepositionSkippedOrElevated} elevated/locked.";
            }

            ShowBalloon(msg, ToolTipIcon.Info);
        }
        catch (Exception ex)
        {
            ShowBalloon($"Restore failed: {ex.Message}", ToolTipIcon.Error);
        }
        finally
        {
            Interlocked.Exchange(ref _isRestoring, 0);
        }
    }

    private void OnOpenSnapshotFolderClicked(object? sender, EventArgs e)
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
            ShowBalloon($"Could not open snapshot folder: {ex.Message}", ToolTipIcon.Error);
        }
    }

    private void OnToggleStartWithWindows(object? sender, EventArgs e)
    {
        try
        {
            bool enable = !IsStartWithWindowsEnabled();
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

            _startWithWindowsItem.Checked = enable;
        }
        catch (Exception ex)
        {
            ShowBalloon($"Failed to update startup setting: {ex.Message}", ToolTipIcon.Error);
        }
    }

    private static bool IsStartWithWindowsEnabled()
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

    private void OnExitClicked(object? sender, EventArgs e)
    {
        CleanupResources();
        ExitThread();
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

            if (IsSnapshotEmpty(snapshot) && _store.HasSnapshotFile())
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

    private void ShowBalloon(string text, ToolTipIcon icon)
    {
        if (_disposed)
        {
            return;
        }

        _notifyIcon.ShowBalloonTip(3000, "Project Rewind", text, icon);
    }

    private void CleanupResources()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _autoSaveTimer.Stop();
        _autoSaveTimer.Dispose();
        _notifyIcon.Visible = false;
        _notifyIcon.Dispose();
        _menu.Dispose();
        _shutdownWindow.DestroyHandle();
        _explorerCapture.Dispose();
        _browserBridge.Dispose();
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
