using System.Runtime.InteropServices;

namespace ProjectRewind.App;

internal sealed class DwellDebouncer
{
    private string? _pendingKey;
    private long _pendingSinceMs;
    private bool _pendingCommitted;
    private long _lastCommittedAtMs;

    internal bool ObserveEvent(string? candidateKey, long nowMs, out bool switchedKey)
    {
        if (string.IsNullOrWhiteSpace(candidateKey))
        {
            switchedKey = _pendingKey is not null;
            _pendingKey = null;
            _pendingCommitted = false;
            return false;
        }

        if (string.Equals(_pendingKey, candidateKey, StringComparison.Ordinal))
        {
            switchedKey = false;
            return false;
        }

        _pendingKey = candidateKey;
        _pendingSinceMs = nowMs;
        _pendingCommitted = false;
        switchedKey = true;
        return true;
    }

    internal bool TryGetCommitDeltaMs(long nowMs, int dwellThresholdMs, out string? keyToCommit, out long dwellDeltaMs)
    {
        if (_pendingKey is null)
        {
            keyToCommit = null;
            dwellDeltaMs = 0;
            return false;
        }

        long elapsedSinceFocusMs = nowMs - _pendingSinceMs;
        if (elapsedSinceFocusMs < dwellThresholdMs)
        {
            keyToCommit = null;
            dwellDeltaMs = 0;
            return false;
        }

        keyToCommit = _pendingKey;
        if (!_pendingCommitted)
        {
            _pendingCommitted = true;
            _lastCommittedAtMs = nowMs;
            dwellDeltaMs = elapsedSinceFocusMs;
            return true;
        }

        dwellDeltaMs = Math.Max(0, nowMs - _lastCommittedAtMs);
        _lastCommittedAtMs = nowMs;
        return dwellDeltaMs > 0;
    }

    internal void Reset()
    {
        _pendingKey = null;
        _pendingCommitted = false;
        _pendingSinceMs = 0;
        _lastCommittedAtMs = 0;
    }
}

internal sealed class TelemetryMonitor : IDisposable
{
    private readonly SqliteRecallStore _recallStore;
    private readonly PrivacyEngine _privacyEngine;
    private readonly BrowserBridgeServer _browserBridge;
    private readonly Func<AppSettings> _getSettings;
    private readonly DwellDebouncer _debouncer = new();
    private readonly object _sync = new();

    private readonly NativeMethods.WinEventDelegate _winEventCallback;
    private nint _foregroundHook;
    private nint _nameChangeHook;
    private readonly System.Windows.Forms.Timer _pollTimer;
    private readonly System.Windows.Forms.Timer _dwellTimer;

    private ForegroundWindowSample? _pendingSample;
    private bool _wasIdle;
    private bool _disposed;
    private int _commitInFlight;

    public TelemetryMonitor(
        SqliteRecallStore recallStore,
        PrivacyEngine privacyEngine,
        BrowserBridgeServer browserBridge,
        Func<AppSettings> getSettings)
    {
        _recallStore = recallStore;
        _privacyEngine = privacyEngine;
        _browserBridge = browserBridge;
        _getSettings = getSettings;

        // Keep callback pinned as an instance field for the lifetime of the hook.
        _winEventCallback = OnWinEvent;

        _dwellTimer = new System.Windows.Forms.Timer
        {
            Interval = Math.Clamp(_getSettings().DwellDebounceSeconds, 1, 10) * 1000
        };
        _dwellTimer.Tick += (_, _) => _ = EvaluateAndCommitAsync();

        _pollTimer = new System.Windows.Forms.Timer
        {
            Interval = 5000
        };
        _pollTimer.Tick += (_, _) => CheckIdleAndExpiry();
    }

    public event EventHandler<long>? SnapshotRecorded;

    internal void Start()
    {
        if (_disposed)
        {
            return;
        }

        if (_foregroundHook == 0)
        {
            _foregroundHook = NativeMethods.SetWinEventHook(
                NativeMethods.EventSystemForeground,
                NativeMethods.EventSystemForeground,
                0,
                _winEventCallback,
                0,
                0,
                NativeMethods.WinEventOutOfContext | NativeMethods.WinEventSkipOwnProcess);
        }

        if (_nameChangeHook == 0)
        {
            _nameChangeHook = NativeMethods.SetWinEventHook(
                NativeMethods.EventObjectNameChange,
                NativeMethods.EventObjectNameChange,
                0,
                _winEventCallback,
                0,
                0,
                NativeMethods.WinEventOutOfContext | NativeMethods.WinEventSkipOwnProcess);
        }

        _pollTimer.Start();
        ObserveForegroundWindow(NativeMethods.GetForegroundWindow());
    }

    internal void ApplySettings(AppSettings settings)
    {
        _dwellTimer.Interval = Math.Clamp(settings.DwellDebounceSeconds, 1, 10) * 1000;
    }

    internal void OnSessionLockChanged(bool isLocked)
    {
        if (_disposed)
        {
            return;
        }

        _privacyEngine.UpdateEnvironmentSignals(isScreenLocked: isLocked);
        if (isLocked)
        {
            _debouncer.Reset();
            _dwellTimer.Stop();
            _recallStore.MarkDeduplicationBreak();
        }
        else
        {
            _recallStore.MarkDeduplicationBreak();
            ObserveForegroundWindow(NativeMethods.GetForegroundWindow());
        }
    }

    internal void NotifyBrowserActivity()
    {
        if (_disposed)
        {
            return;
        }

        nint fg = NativeMethods.GetForegroundWindow();
        if (fg != 0)
        {
            ObserveForegroundWindow(fg, forceBrowserRefresh: true);
        }
    }

    internal static uint GetSystemIdleMilliseconds()
    {
        var lii = new NativeMethods.LASTINPUTINFO
        {
            cbSize = (uint)Marshal.SizeOf<NativeMethods.LASTINPUTINFO>()
        };

        if (!NativeMethods.GetLastInputInfo(ref lii))
        {
            return 0;
        }

        uint nowTicks = NativeMethods.GetTickCount();
        return unchecked(nowTicks - lii.dwTime);
    }

    private void OnWinEvent(
        nint hWinEventHook,
        uint eventType,
        nint hwnd,
        int idObject,
        int idChild,
        uint dwEventThread,
        uint dwmsEventTime)
    {
        if (_disposed || hwnd == 0)
        {
            return;
        }

        if (eventType == NativeMethods.EventObjectNameChange)
        {
            if (idObject != NativeMethods.ObjIdWindow ||
                idChild != NativeMethods.ChildIdSelf ||
                hwnd != NativeMethods.GetForegroundWindow())
            {
                return;
            }
        }

        ObserveForegroundWindow(hwnd);
    }

    private void ObserveForegroundWindow(nint hwnd, bool forceBrowserRefresh = false)
    {
        ForegroundWindowSample? sample = hwnd != 0 ? WindowCapture.TryInspectForegroundWindow(hwnd) : null;
        if (sample is null)
        {
            lock (_sync)
            {
                _pendingSample = null;
                _debouncer.Reset();
            }

            _dwellTimer.Stop();
            _privacyEngine.UpdateEnvironmentSignals(privacyPauseReason: null, updatePrivacyReason: true);
            return;
        }

        if (_privacyEngine.IsWindowBlocked(sample.AppName, sample.ExePath, sample.WindowTitle, out string? pattern))
        {
            lock (_sync)
            {
                _pendingSample = null;
                _debouncer.Reset();
            }

            _dwellTimer.Stop();
            _privacyEngine.UpdateEnvironmentSignals(
                privacyPauseReason: $"Privacy Rule ({pattern})",
                updatePrivacyReason: true);
            return;
        }

        _privacyEngine.UpdateEnvironmentSignals(privacyPauseReason: null, updatePrivacyReason: true);

        long nowMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        string candidateKey = $"{sample.AppName}|{sample.WindowTitle}|{sample.DocPath}";
        lock (_sync)
        {
            _pendingSample = sample;
            _debouncer.ObserveEvent(candidateKey, nowMs, out bool switched);
            if (switched || forceBrowserRefresh)
            {
                _dwellTimer.Stop();
                _dwellTimer.Interval = Math.Clamp(_getSettings().DwellDebounceSeconds, 1, 10) * 1000;
                _dwellTimer.Start();
            }
        }
    }

    private void CheckIdleAndExpiry()
    {
        if (_disposed)
        {
            return;
        }

        _privacyEngine.RefreshManualExpiry();

        AppSettings settings = _getSettings();
        uint idleMs = GetSystemIdleMilliseconds();
        uint thresholdMs = (uint)Math.Clamp(settings.IdleTimeoutSeconds, 30, 3600) * 1000;
        bool isIdle = idleMs >= thresholdMs;

        if (isIdle != _wasIdle)
        {
            _wasIdle = isIdle;
            _privacyEngine.UpdateEnvironmentSignals(isIdle: isIdle);
            if (isIdle)
            {
                _debouncer.Reset();
                _dwellTimer.Stop();
                _recallStore.MarkDeduplicationBreak();
            }
            else
            {
                _recallStore.MarkDeduplicationBreak();
                ObserveForegroundWindow(NativeMethods.GetForegroundWindow());
            }

            return;
        }

        if (!isIdle && _privacyEngine.GetStatus().State == RecordingState.Active)
        {
            _ = EvaluateAndCommitAsync();
        }
    }

    private async Task EvaluateAndCommitAsync()
    {
        if (_disposed || Interlocked.CompareExchange(ref _commitInFlight, 1, 0) != 0)
        {
            return;
        }

        try
        {
            AppSettings settings = _getSettings();
            if (!settings.AutoSaveEnabled)
            {
                return;
            }

            uint idleMs = GetSystemIdleMilliseconds();
            uint thresholdMs = (uint)Math.Clamp(settings.IdleTimeoutSeconds, 30, 3600) * 1000;
            if (idleMs >= thresholdMs)
            {
                if (!_wasIdle)
                {
                    _wasIdle = true;
                    _privacyEngine.UpdateEnvironmentSignals(isIdle: true);
                    _recallStore.MarkDeduplicationBreak();
                }

                return;
            }

            ForegroundWindowSample? sample;
            long nowMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            long dwellDeltaMs;
            int dwellThresholdMs = Math.Clamp(settings.DwellDebounceSeconds, 1, 10) * 1000;

            lock (_sync)
            {
                sample = _pendingSample;
                if (sample is null || !_debouncer.TryGetCommitDeltaMs(nowMs, dwellThresholdMs, out _, out dwellDeltaMs))
                {
                    return;
                }
            }

            if (_privacyEngine.IsWindowBlocked(sample.AppName, sample.ExePath, sample.WindowTitle, out string? winPattern))
            {
                _privacyEngine.UpdateEnvironmentSignals(
                    privacyPauseReason: $"Privacy Rule ({winPattern})",
                    updatePrivacyReason: true);
                return;
            }

            if (_privacyEngine.GetStatus().State != RecordingState.Active)
            {
                return;
            }

            IReadOnlyList<CapturedBrowserSession> sessions = _browserBridge.GetCachedBrowserSessions();
            bool isBrowserForeground = WindowCapture.IsChromiumBrowserExecutable(sample.ExePath);
            if (isBrowserForeground && WindowCapture.GetBridgeBrowserName(sample.ExePath) is string browserName &&
                _browserBridge.IsBrowserConnected(browserName))
            {
                sessions = await _browserBridge.CaptureBrowsersAsync(600).ConfigureAwait(false);
            }

            (IReadOnlyList<RecallTabEntry> allowedTabs, bool activeTabBlocked, string? tabReason) =
                _privacyEngine.FilterBrowserTabs(sessions);

            if (activeTabBlocked)
            {
                _privacyEngine.UpdateEnvironmentSignals(
                    privacyPauseReason: tabReason ?? "Privacy Rule",
                    updatePrivacyReason: true);
                return;
            }

            if (_privacyEngine.GetStatus().State != RecordingState.Active)
            {
                return;
            }

            long snapshotId = await Task.Run(() =>
                _recallStore.RecordSnapshotOrIncrementDwell(
                    nowMs,
                    sample.AppName,
                    sample.WindowTitle,
                    sample.ExePath,
                    sample.DocPath,
                    idleMs,
                    allowedTabs,
                    dwellDeltaMs)).ConfigureAwait(false);

            SnapshotRecorded?.Invoke(this, snapshotId);
        }
        catch
        {
            // Keep telemetry silent and non-blocking.
        }
        finally
        {
            Interlocked.Exchange(ref _commitInFlight, 0);
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _pollTimer.Stop();
        _pollTimer.Dispose();
        _dwellTimer.Stop();
        _dwellTimer.Dispose();

        if (_foregroundHook != 0)
        {
            NativeMethods.UnhookWinEvent(_foregroundHook);
            _foregroundHook = 0;
        }

        if (_nameChangeHook != 0)
        {
            NativeMethods.UnhookWinEvent(_nameChangeHook);
            _nameChangeHook = 0;
        }
    }
}
