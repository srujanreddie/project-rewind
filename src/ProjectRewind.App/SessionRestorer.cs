using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace ProjectRewind.App;

internal static class SessionRestorer
{
    private const int HwndWaitTimeoutMs = 12000;
    private const int PollIntervalMs = 100;

    internal static (BoundsRect ClampedScreenBounds, MonitorWorkArea TargetMonitor) ComputeMonitorClamp(
        BoundsRect savedScreenBounds,
        IReadOnlyList<MonitorWorkArea> monitors)
    {
        if (monitors.Count == 0)
        {
            var fallback = new MonitorWorkArea(savedScreenBounds, savedScreenBounds, true);
            return (savedScreenBounds, fallback);
        }

        MonitorWorkArea? best = null;
        long bestArea = 0;

        foreach (MonitorWorkArea monitor in monitors)
        {
            int ix = Math.Max(0, Math.Min(savedScreenBounds.Right, monitor.WorkArea.Right) -
                                 Math.Max(savedScreenBounds.Left, monitor.WorkArea.Left));
            int iy = Math.Max(0, Math.Min(savedScreenBounds.Bottom, monitor.WorkArea.Bottom) -
                                 Math.Max(savedScreenBounds.Top, monitor.WorkArea.Top));
            long area = (long)ix * iy;
            if (area > bestArea)
            {
                bestArea = area;
                best = monitor;
            }
        }

        if (best is null)
        {
            double cx = savedScreenBounds.Left + savedScreenBounds.Width / 2.0;
            double cy = savedScreenBounds.Top + savedScreenBounds.Height / 2.0;
            double bestDistSq = double.MaxValue;

            foreach (MonitorWorkArea monitor in monitors)
            {
                double nx = Math.Clamp(cx, monitor.WorkArea.Left, monitor.WorkArea.Right);
                double ny = Math.Clamp(cy, monitor.WorkArea.Top, monitor.WorkArea.Bottom);
                double dx = cx - nx;
                double dy = cy - ny;
                double distSq = dx * dx + dy * dy;

                if (distSq < bestDistSq || (Math.Abs(distSq - bestDistSq) < 0.001 && monitor.IsPrimary))
                {
                    bestDistSq = distSq;
                    best = monitor;
                }
            }
        }

        MonitorWorkArea target = best ?? monitors.FirstOrDefault(m => m.IsPrimary) ?? monitors[0];

        int width = Math.Max(1, Math.Min(savedScreenBounds.Width, Math.Max(1, target.WorkArea.Width)));
        int height = Math.Max(1, Math.Min(savedScreenBounds.Height, Math.Max(1, target.WorkArea.Height)));
        int maxLeft = Math.Max(target.WorkArea.Left, target.WorkArea.Right - width);
        int maxTop = Math.Max(target.WorkArea.Top, target.WorkArea.Bottom - height);
        int left = Math.Clamp(savedScreenBounds.Left, target.WorkArea.Left, maxLeft);
        int top = Math.Clamp(savedScreenBounds.Top, target.WorkArea.Top, maxTop);

        return (new BoundsRect(left, top, width, height), target);
    }

    internal static NativeMethods.WINDOWPLACEMENT BuildWindowPlacement(
        BoundsRect savedScreenBounds,
        int showCmd,
        IReadOnlyList<MonitorWorkArea> monitors)
    {
        (BoundsRect clamped, MonitorWorkArea target) = ComputeMonitorClamp(savedScreenBounds, monitors);
        NativeMethods.RECT workspaceRect = WindowCapture.ScreenToWorkspaceRect(clamped, target);

        return new NativeMethods.WINDOWPLACEMENT
        {
            length = (uint)Marshal.SizeOf<NativeMethods.WINDOWPLACEMENT>(),
            flags = 0,
            showCmd = (uint)WindowCapture.NormalizeShowCmd((uint)showCmd),
            ptMinPosition = new NativeMethods.POINT { X = -1, Y = -1 },
            ptMaxPosition = new NativeMethods.POINT { X = -1, Y = -1 },
            rcNormalPosition = workspaceRect
        };
    }

    internal static LaunchTarget? ResolveLaunchTarget(
        CapturedWindow window,
        Func<string, bool>? fileExists = null,
        string? localAppData = null)
    {
        fileExists ??= File.Exists;
        localAppData ??= Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

        if (string.IsNullOrWhiteSpace(window.ExecutablePath))
        {
            return null;
        }

        if (!string.IsNullOrWhiteSpace(window.Aumid))
        {
            string exeName = Path.GetFileName(window.ExecutablePath);
            if (!string.IsNullOrWhiteSpace(exeName) && !string.IsNullOrWhiteSpace(window.Arguments))
            {
                string aliasPath = Path.Combine(localAppData, "Microsoft", "WindowsApps", exeName);
                if (fileExists(aliasPath))
                {
                    return new LaunchTarget(aliasPath, window.Arguments, UseShellExecute: true, WorkingDirectory: null);
                }
            }

            return new LaunchTarget(
                window.ExecutablePath,
                window.Arguments,
                UseShellExecute: false,
                WorkingDirectory: null,
                Aumid: window.Aumid,
                UseActivationManager: true);
        }

        if (IsWindowsAppsExecutable(window.ExecutablePath))
        {
            string exeName = Path.GetFileName(window.ExecutablePath);
            if (!string.IsNullOrWhiteSpace(exeName))
            {
                string aliasPath = Path.Combine(localAppData, "Microsoft", "WindowsApps", exeName);
                if (fileExists(aliasPath))
                {
                    return new LaunchTarget(aliasPath, window.Arguments, UseShellExecute: true, WorkingDirectory: null);
                }
            }

            return null;
        }

        if (!fileExists(window.ExecutablePath))
        {
            return null;
        }

        return new LaunchTarget(
            window.ExecutablePath,
            window.Arguments,
            UseShellExecute: false,
            WorkingDirectory: Path.GetDirectoryName(window.ExecutablePath));
    }

    internal static (
        IReadOnlyList<CapturedWindow> WindowsToLaunch,
        IReadOnlyList<CapturedExplorerWindow> ExplorersToLaunch,
        int AlreadyRunningSkipped) ComputePendingLaunches(
        SessionSnapshot snapshot,
        IReadOnlyList<CapturedWindow> runningWindows,
        IReadOnlyList<CapturedExplorerWindow> runningExplorers,
        Func<string, bool>? isBridgeBrowserOwned = null)
    {
        int skipped = 0;

        bool IsOwnedBrowserSession(string? executablePath)
        {
            if (string.IsNullOrWhiteSpace(executablePath))
            {
                return false;
            }

            if (string.Equals(Path.GetFileName(executablePath), "firefox.exe", StringComparison.OrdinalIgnoreCase))
            {
                return snapshot.Browsers?.Any(b =>
                    string.Equals(b.Browser, "firefox", StringComparison.OrdinalIgnoreCase) &&
                    b.Windows.Count > 0) == true;
            }

            string? bridgeName = WindowCapture.GetBridgeBrowserName(executablePath);
            if (bridgeName is null)
            {
                return false;
            }

            if (isBridgeBrowserOwned?.Invoke(bridgeName) == true)
            {
                return true;
            }

            return snapshot.Browsers?.Any(b =>
                string.Equals(b.Browser, bridgeName, StringComparison.OrdinalIgnoreCase) &&
                b.Windows.Count > 0) == true;
        }

        var runningWindowCounts = new Dictionary<(string Identity, string Args), int>();
        foreach (CapturedWindow running in runningWindows)
        {
            if (IsOwnedBrowserSession(running.ExecutablePath))
            {
                continue;
            }

            var key = BuildWindowMatchKey(running);
            runningWindowCounts[key] = runningWindowCounts.GetValueOrDefault(key) + 1;
        }

        var windowsToLaunch = new List<CapturedWindow>();
        foreach (CapturedWindow saved in snapshot.Windows)
        {
            if (WindowCapture.IsExcludedProcessName(saved.ExecutablePath) ||
                IsOwnedBrowserSession(saved.ExecutablePath))
            {
                continue;
            }

            var key = BuildWindowMatchKey(saved);
            if (runningWindowCounts.TryGetValue(key, out int count) && count > 0)
            {
                runningWindowCounts[key] = count - 1;
                skipped++;
                continue;
            }

            windowsToLaunch.Add(saved);
        }

        var runningExplorerCounts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (CapturedExplorerWindow runningExp in runningExplorers)
        {
            string normalized = NormalizeFolderPath(runningExp.FolderPath);
            runningExplorerCounts[normalized] = runningExplorerCounts.GetValueOrDefault(normalized) + 1;
        }

        var explorersToLaunch = new List<CapturedExplorerWindow>();
        foreach (CapturedExplorerWindow savedExp in snapshot.ExplorerWindows)
        {
            string normalized = NormalizeFolderPath(savedExp.FolderPath);
            if (runningExplorerCounts.TryGetValue(normalized, out int count) && count > 0)
            {
                runningExplorerCounts[normalized] = count - 1;
                skipped++;
                continue;
            }

            explorersToLaunch.Add(savedExp);
        }

        return (windowsToLaunch, explorersToLaunch, skipped);
    }

    internal static bool IsWindowsAppsExecutable(string? executablePath)
        => !string.IsNullOrWhiteSpace(executablePath) &&
           executablePath.Contains("\\WindowsApps\\", StringComparison.OrdinalIgnoreCase);

    internal static string NormalizeFolderPath(string path)
    {
        string trimmed = path.Trim();
        try
        {
            return Path.GetFullPath(trimmed).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        }
        catch
        {
            return trimmed.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        }
    }

    internal static SessionSnapshot BuildFilteredSnapshot(
        SessionSnapshot source,
        IReadOnlySet<int> selectedWindowIndices,
        IReadOnlySet<int> selectedExplorerIndices,
        IReadOnlySet<(int BrowserIndex, int WindowIndex, int TabIndex)> selectedBrowserTabs)
    {
        var windows = new List<CapturedWindow>();
        for (int i = 0; i < source.Windows.Count; i++)
        {
            if (selectedWindowIndices.Contains(i))
            {
                windows.Add(source.Windows[i]);
            }
        }

        var explorers = new List<CapturedExplorerWindow>();
        for (int i = 0; i < source.ExplorerWindows.Count; i++)
        {
            if (selectedExplorerIndices.Contains(i))
            {
                explorers.Add(source.ExplorerWindows[i]);
            }
        }

        List<CapturedBrowserSession>? browsers = null;
        if (source.Browsers is { Count: > 0 })
        {
            var filteredBrowsers = new List<CapturedBrowserSession>();
            for (int bIdx = 0; bIdx < source.Browsers.Count; bIdx++)
            {
                CapturedBrowserSession session = source.Browsers[bIdx];
                var filteredWindows = new List<CapturedBrowserWindow>();

                for (int wIdx = 0; wIdx < session.Windows.Count; wIdx++)
                {
                    CapturedBrowserWindow win = session.Windows[wIdx];
                    var keptTabs = new List<CapturedBrowserTab>();

                    for (int tIdx = 0; tIdx < win.Tabs.Count; tIdx++)
                    {
                        if (selectedBrowserTabs.Contains((bIdx, wIdx, tIdx)))
                        {
                            keptTabs.Add(win.Tabs[tIdx] with { Index = keptTabs.Count });
                        }
                    }

                    if (keptTabs.Count == 0)
                    {
                        continue;
                    }

                    if (!keptTabs.Any(t => t.Active))
                    {
                        keptTabs[0] = keptTabs[0] with { Active = true };
                    }

                    filteredWindows.Add(win with { Tabs = keptTabs });
                }

                if (filteredWindows.Count > 0)
                {
                    filteredBrowsers.Add(session with { Windows = filteredWindows });
                }
            }

            if (filteredBrowsers.Count > 0)
            {
                browsers = filteredBrowsers;
            }
        }

        return new SessionSnapshot(source.CapturedAtUtc, windows, explorers, browsers);
    }

    internal static Task<RestoreSummary> RestoreAsync(
        SessionSnapshot snapshot,
        ExplorerCapture explorerCapture,
        BrowserBridgeServer? browserBridge = null,
        CancellationToken cancellationToken = default)
        => RestoreAsync(
            snapshot,
            explorerCapture,
            browserBridge,
            RestoreLayoutPreset.SavedPositions,
            cancellationToken);

    internal static async Task<RestoreSummary> RestoreAsync(
        SessionSnapshot snapshot,
        ExplorerCapture explorerCapture,
        BrowserBridgeServer? browserBridge,
        RestoreLayoutPreset layoutPreset,
        CancellationToken cancellationToken = default)
    {
        SessionSnapshot effectiveSnapshot = layoutPreset == RestoreLayoutPreset.SavedPositions
            ? snapshot
            : ApplyAdaptiveLayoutToSnapshot(snapshot, layoutPreset, WindowCapture.GetMonitorWorkAreas());

        Func<string, bool>? isBridgeBrowserOwned = browserBridge is null
            ? null
            : browserBridge.IsBrowserConnected;

        Task<RestoreSummary> desktopTask = Task.Run(
            () => Restore(effectiveSnapshot, explorerCapture, isBridgeBrowserOwned, cancellationToken),
            cancellationToken);

        IReadOnlyList<CapturedBrowserSession> allBrowsers = effectiveSnapshot.Browsers ?? Array.Empty<CapturedBrowserSession>();
        CapturedBrowserSession[] bridgeBrowsers = allBrowsers
            .Where(BrowserBridge.IsBrowserRestoreCandidate)
            .ToArray();
        CapturedBrowserSession[] firefoxBrowsers = allBrowsers
            .Where(b => string.Equals(b.Browser, "firefox", StringComparison.OrdinalIgnoreCase) && b.Windows.Count > 0)
            .ToArray();

        if ((browserBridge is null || bridgeBrowsers.Length == 0) && firefoxBrowsers.Length == 0)
        {
            return await desktopTask.ConfigureAwait(false);
        }

        Task<int> bridgeTask = browserBridge is not null && bridgeBrowsers.Length > 0
            ? browserBridge.RestoreBrowsersAsync(bridgeBrowsers, cancellationToken)
            : Task.FromResult(0);

        Task<int> firefoxTask = firefoxBrowsers.Length > 0
            ? Task.Run(() => RestoreFirefoxSessions(effectiveSnapshot, firefoxBrowsers, cancellationToken), cancellationToken)
            : Task.FromResult(0);

        await Task.WhenAll(desktopTask, bridgeTask, firefoxTask).ConfigureAwait(false);

        RestoreSummary desktopSummary = await desktopTask.ConfigureAwait(false);
        int browserWindowsRestored = (await bridgeTask.ConfigureAwait(false)) + (await firefoxTask.ConfigureAwait(false));
        return desktopSummary with { BrowserWindowsRestored = browserWindowsRestored };
    }

    internal static RestoreSummary Restore(
        SessionSnapshot snapshot,
        ExplorerCapture explorerCapture,
        CancellationToken cancellationToken = default)
        => Restore(snapshot, explorerCapture, isBridgeBrowserOwned: null, cancellationToken);

    internal static RestoreSummary Restore(
        SessionSnapshot snapshot,
        ExplorerCapture explorerCapture,
        Func<string, bool>? isBridgeBrowserOwned,
        CancellationToken cancellationToken = default)
    {
        List<CapturedWindow> runningWindows = WindowCapture.CaptureWindows(isBridgeBrowserOwned);
        IReadOnlyList<CapturedExplorerWindow> runningExplorers = explorerCapture.CaptureExplorerWindows(1500);

        (IReadOnlyList<CapturedWindow> windowsToLaunch,
         IReadOnlyList<CapturedExplorerWindow> explorersToLaunch,
         int alreadyRunningSkipped) = ComputePendingLaunches(
            snapshot,
            runningWindows,
            runningExplorers,
            isBridgeBrowserOwned);

        IReadOnlyList<MonitorWorkArea> monitors = WindowCapture.GetMonitorWorkAreas();

        int appsRestored = 0;
        int explorerRestored = 0;
        int missingOrFailed = 0;
        int repositionSkipped = 0;
        var restoredChromiumFallbackExes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (CapturedWindow window in windowsToLaunch)
        {
            cancellationToken.ThrowIfCancellationRequested();

            CapturedWindow effectiveWindow = ApplyChromiumRestoreFallback(window, restoredChromiumFallbackExes, out bool skipDuplicateBlank);
            if (skipDuplicateBlank)
            {
                continue;
            }

            LaunchTarget? target = ResolveLaunchTarget(effectiveWindow);
            if (target is null)
            {
                missingOrFailed++;
                continue;
            }

            HashSet<nint> beforeHwnds = CaptureCurrentAppHwnds(isBridgeBrowserOwned);
            Process? started = null;
            uint activatedPid = 0;
            bool launched = false;

            if (target.UseActivationManager && !string.IsNullOrWhiteSpace(target.Aumid))
            {
                launched = TryActivateApplication(target.Aumid, target.Arguments, out activatedPid);
                if (!launched)
                {
                    started = TryStartProcess(new LaunchTarget(
                        "explorer.exe",
                        $"shell:AppsFolder\\{target.Aumid}",
                        UseShellExecute: true,
                        WorkingDirectory: null));
                    launched = started is not null;
                }
            }
            else
            {
                started = TryStartProcess(target);
                launched = started is not null;
            }

            if (!launched)
            {
                missingOrFailed++;
                continue;
            }

            try
            {
                int waitPid = activatedPid > 0 ? (int)activatedPid : GetSafeProcessId(started);
                nint hwnd = WaitForNewAppWindow(waitPid, window, beforeHwnds, isBridgeBrowserOwned, cancellationToken);
                if (hwnd == 0)
                {
                    missingOrFailed++;
                    continue;
                }

                appsRestored++;
                if (!ApplyWindowPlacementWithStabilize(hwnd, window.NormalBounds, window.ShowCmd, monitors, cancellationToken))
                {
                    repositionSkipped++;
                }
            }
            finally
            {
                started?.Dispose();
            }
        }

        foreach (CapturedExplorerWindow explorer in explorersToLaunch)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (!Directory.Exists(explorer.FolderPath))
            {
                missingOrFailed++;
                continue;
            }

            HashSet<nint> beforeHwnds = explorerCapture
                .CaptureExplorerWindows(1000)
                .Select(e => e.Hwnd)
                .Where(h => h != 0)
                .ToHashSet();

            Process? proc = TryStartProcess(new LaunchTarget(
                "explorer.exe",
                $"\"{explorer.FolderPath}\"",
                UseShellExecute: true,
                WorkingDirectory: null));

            if (proc is null)
            {
                missingOrFailed++;
                continue;
            }

            proc.Dispose();

            nint hwnd = WaitForNewExplorerWindow(explorerCapture, explorer.FolderPath, beforeHwnds, cancellationToken);
            if (hwnd == 0)
            {
                missingOrFailed++;
                continue;
            }

            explorerRestored++;
            if (!ApplyWindowPlacementWithStabilize(hwnd, explorer.NormalBounds, explorer.ShowCmd, monitors, cancellationToken))
            {
                repositionSkipped++;
            }
        }

        return new RestoreSummary(
            SnapshotFound: true,
            AppsRestored: appsRestored,
            ExplorerRestored: explorerRestored,
            AlreadyRunningSkipped: alreadyRunningSkipped,
            MissingOrFailedSkipped: missingOrFailed,
            RepositionSkippedOrElevated: repositionSkipped);
    }

    internal static CapturedWindow ApplyChromiumRestoreFallback(
        CapturedWindow window,
        ISet<string> restoredChromiumFallbackExes,
        out bool skipDuplicateBlank)
    {
        skipDuplicateBlank = false;
        if (!WindowCapture.IsChromiumBrowserExecutable(window.ExecutablePath) ||
            !string.IsNullOrWhiteSpace(window.Arguments))
        {
            return window;
        }

        string exeKey = Path.GetFileName(window.ExecutablePath);
        if (!restoredChromiumFallbackExes.Add(exeKey))
        {
            skipDuplicateBlank = true;
            return window;
        }

        return window with { Arguments = "--restore-last-session" };
    }

    private static int RestoreFirefoxSessions(
        SessionSnapshot snapshot,
        IReadOnlyList<CapturedBrowserSession> firefoxBrowsers,
        CancellationToken cancellationToken)
    {
        string? firefoxExe = ResolveFirefoxExecutable(snapshot);
        if (string.IsNullOrWhiteSpace(firefoxExe))
        {
            return 0;
        }

        IReadOnlyList<MonitorWorkArea> monitors = WindowCapture.GetMonitorWorkAreas();
        int restoredWindows = 0;

        foreach (CapturedBrowserSession session in firefoxBrowsers)
        {
            foreach (CapturedBrowserWindow win in session.Windows)
            {
                cancellationToken.ThrowIfCancellationRequested();

                string[] urls = win.Tabs
                    .OrderBy(t => t.Index)
                    .Select(t => t.Url?.Trim() ?? string.Empty)
                    .Where(IsSafeFirefoxLaunchUrl)
                    .ToArray();

                if (urls.Length == 0)
                {
                    continue;
                }

                HashSet<nint> beforeHwnds = CaptureCurrentAppHwnds(isBridgeBrowserOwned: null);
                Process? proc = TryStartProcess(new LaunchTarget(
                    firefoxExe,
                    $"-new-window \"{urls[0]}\"",
                    UseShellExecute: true,
                    WorkingDirectory: null));

                if (proc is null)
                {
                    continue;
                }

                try
                {
                    int pid = GetSafeProcessId(proc);
                    var dummyTarget = new CapturedWindow(
                        firefoxExe,
                        null,
                        false,
                        null,
                        new BoundsRect(win.Left, win.Top, win.Width, win.Height),
                        FirefoxStateToShowCmd(win.State));

                    nint hwnd = WaitForNewAppWindow(pid, dummyTarget, beforeHwnds, isBridgeBrowserOwned: null, cancellationToken);
                    if (hwnd != 0)
                    {
                        ApplyWindowPlacementWithStabilize(
                            hwnd,
                            dummyTarget.NormalBounds,
                            dummyTarget.ShowCmd,
                            monitors,
                            cancellationToken);
                    }

                    restoredWindows++;

                    for (int i = 1; i < urls.Length; i++)
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        using Process? tabProc = TryStartProcess(new LaunchTarget(
                            firefoxExe,
                            $"-new-tab \"{urls[i]}\"",
                            UseShellExecute: true,
                            WorkingDirectory: null));
                        Thread.Sleep(150);
                    }
                }
                finally
                {
                    proc.Dispose();
                }
            }
        }

        return restoredWindows;
    }

    private static string? ResolveFirefoxExecutable(SessionSnapshot snapshot)
    {
        CapturedWindow? captured = snapshot.Windows.FirstOrDefault(w =>
            string.Equals(Path.GetFileName(w.ExecutablePath), "firefox.exe", StringComparison.OrdinalIgnoreCase) &&
            File.Exists(w.ExecutablePath));
        if (captured is not null)
        {
            return captured.ExecutablePath;
        }

        string[] candidates =
        [
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Mozilla Firefox", "firefox.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Mozilla Firefox", "firefox.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Mozilla Firefox", "firefox.exe")
        ];

        return candidates.FirstOrDefault(File.Exists) ?? "firefox.exe";
    }

    private static bool IsSafeFirefoxLaunchUrl(string url)
        => !string.IsNullOrWhiteSpace(url) &&
           (url.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
            url.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ||
            url.StartsWith("file://", StringComparison.OrdinalIgnoreCase));

    private static int FirefoxStateToShowCmd(string? state) =>
        state?.Trim().ToLowerInvariant() switch
        {
            "maximized" => NativeMethods.SwShowMaximized,
            "minimized" => NativeMethods.SwShowMinimized,
            _ => NativeMethods.SwShowNormal
        };

    private static (string Identity, string Args) BuildWindowMatchKey(CapturedWindow window)
    {
        string identity;
        if (!string.IsNullOrWhiteSpace(window.Aumid))
        {
            identity = "aumid:" + window.Aumid.Trim().ToUpperInvariant();
        }
        else if (IsWindowsAppsExecutable(window.ExecutablePath))
        {
            identity = "name:" + Path.GetFileName(window.ExecutablePath).ToUpperInvariant();
        }
        else
        {
            identity = "exe:" + NormalizeFolderPath(window.ExecutablePath).ToUpperInvariant();
        }

        string args = (window.Arguments ?? string.Empty).Trim();
        return (identity, args);
    }

    private static Process? TryStartProcess(LaunchTarget target)
    {
        var psi = new ProcessStartInfo
        {
            FileName = target.FileName,
            Arguments = target.Arguments ?? string.Empty,
            UseShellExecute = target.UseShellExecute,
            WorkingDirectory = target.WorkingDirectory ?? string.Empty
        };

        try
        {
            return Process.Start(psi);
        }
        catch (Win32Exception ex) when (!target.UseShellExecute && ex.NativeErrorCode != NativeMethods.ErrorAccessDenied)
        {
            try
            {
                psi.UseShellExecute = true;
                return Process.Start(psi);
            }
            catch
            {
                return null;
            }
        }
        catch
        {
            return null;
        }
    }

    private static bool TryActivateApplication(string aumid, string? arguments, out uint processId)
    {
        processId = 0;
        object? managerObj = null;
        try
        {
            Type? mgrType = Type.GetTypeFromCLSID(NativeMethods.ClsidApplicationActivationManager);
            if (mgrType is null)
            {
                return false;
            }

            managerObj = Activator.CreateInstance(mgrType);
            if (managerObj is not NativeMethods.IApplicationActivationManager manager)
            {
                return false;
            }

            int hr = manager.ActivateApplication(aumid, arguments, 0, out processId);
            return hr >= 0;
        }
        catch
        {
            return false;
        }
        finally
        {
            if (managerObj is not null && Marshal.IsComObject(managerObj))
            {
                Marshal.FinalReleaseComObject(managerObj);
            }
        }
    }

    private static int GetSafeProcessId(Process? proc)
    {
        if (proc is null)
        {
            return -1;
        }

        try
        {
            return proc.Id;
        }
        catch
        {
            return -1;
        }
    }

    private static HashSet<nint> CaptureCurrentAppHwnds(Func<string, bool>? isBridgeBrowserOwned)
        => WindowCapture.CaptureWindows(isBridgeBrowserOwned)
            .Select(w => w.Hwnd)
            .Where(h => h != 0)
            .ToHashSet();

    private static nint WaitForNewAppWindow(
        int startedPid,
        CapturedWindow target,
        HashSet<nint> beforeHwnds,
        Func<string, bool>? isBridgeBrowserOwned,
        CancellationToken cancellationToken)
    {
        string expectedFileName = Path.GetFileName(target.ExecutablePath);
        var sw = Stopwatch.StartNew();

        while (sw.ElapsedMilliseconds < HwndWaitTimeoutMs)
        {
            cancellationToken.ThrowIfCancellationRequested();

            List<CapturedWindow> current = WindowCapture.CaptureWindows(isBridgeBrowserOwned);
            foreach (CapturedWindow candidate in current)
            {
                if (candidate.Hwnd == 0 || beforeHwnds.Contains(candidate.Hwnd))
                {
                    continue;
                }

                NativeMethods.GetWindowThreadProcessId(candidate.Hwnd, out uint pid);
                if (startedPid > 0 &&
                    (pid == (uint)startedPid || WindowCapture.HasChildProcessId(candidate.Hwnd, (uint)startedPid)))
                {
                    return candidate.Hwnd;
                }

                if (!string.IsNullOrWhiteSpace(target.Aumid) &&
                    string.Equals(candidate.Aumid, target.Aumid, StringComparison.OrdinalIgnoreCase))
                {
                    return candidate.Hwnd;
                }

                if (!string.IsNullOrWhiteSpace(expectedFileName) &&
                    string.Equals(Path.GetFileName(candidate.ExecutablePath), expectedFileName, StringComparison.OrdinalIgnoreCase))
                {
                    return candidate.Hwnd;
                }
            }

            Thread.Sleep(PollIntervalMs);
        }

        return 0;
    }

    private static nint WaitForNewExplorerWindow(
        ExplorerCapture explorerCapture,
        string expectedFolderPath,
        HashSet<nint> beforeHwnds,
        CancellationToken cancellationToken)
    {
        string normalizedExpected = NormalizeFolderPath(expectedFolderPath);
        var sw = Stopwatch.StartNew();

        while (sw.ElapsedMilliseconds < HwndWaitTimeoutMs)
        {
            cancellationToken.ThrowIfCancellationRequested();

            IReadOnlyList<CapturedExplorerWindow> current = explorerCapture.CaptureExplorerWindows(600);
            foreach (CapturedExplorerWindow candidate in current)
            {
                if (candidate.Hwnd == 0 || beforeHwnds.Contains(candidate.Hwnd))
                {
                    continue;
                }

                if (string.Equals(NormalizeFolderPath(candidate.FolderPath), normalizedExpected, StringComparison.OrdinalIgnoreCase))
                {
                    return candidate.Hwnd;
                }
            }

            Thread.Sleep(150);
        }

        return 0;
    }

    private static bool ApplyWindowPlacementWithStabilize(
        nint hwnd,
        BoundsRect savedScreenBounds,
        int showCmd,
        IReadOnlyList<MonitorWorkArea> monitors,
        CancellationToken cancellationToken)
    {
        NativeMethods.WINDOWPLACEMENT wp = BuildWindowPlacement(savedScreenBounds, showCmd, monitors);
        if (!NativeMethods.SetWindowPlacement(hwnd, ref wp))
        {
            return false;
        }

        (BoundsRect clamped, _) = ComputeMonitorClamp(savedScreenBounds, monitors);
        int normalizedShowCmd = WindowCapture.NormalizeShowCmd((uint)showCmd);

        if (normalizedShowCmd == NativeMethods.SwShowNormal)
        {
            ApplySetWindowPosIfNeeded(hwnd, clamped);
        }

        // Re-apply at 150ms and 500ms if Electron/WinUI3/Chromium apps override startup bounds.
        foreach (int delayMs in new[] { 150, 350 })
        {
            cancellationToken.ThrowIfCancellationRequested();
            Thread.Sleep(delayMs);

            bool placementMismatch = WindowCapture.TryGetWindowPlacementBounds(hwnd, out BoundsRect actual, out int actualShowCmd) &&
                                     (actual != clamped || actualShowCmd != normalizedShowCmd);
            bool normalRectMismatch = normalizedShowCmd == NativeMethods.SwShowNormal &&
                                      IsWindowRectMismatched(hwnd, clamped);

            if (placementMismatch || normalRectMismatch)
            {
                NativeMethods.SetWindowPlacement(hwnd, ref wp);
                if (normalizedShowCmd == NativeMethods.SwShowNormal)
                {
                    ApplySetWindowPosIfNeeded(hwnd, clamped);
                }
            }
        }

        return true;
    }

    private static bool IsWindowRectMismatched(nint hwnd, BoundsRect expected)
    {
        if (!NativeMethods.GetWindowRect(hwnd, out NativeMethods.RECT rect))
        {
            return false;
        }

        return rect.Left != expected.Left ||
               rect.Top != expected.Top ||
               rect.Width != expected.Width ||
               rect.Height != expected.Height;
    }

    private static void ApplySetWindowPosIfNeeded(nint hwnd, BoundsRect clamped)
    {
        if (IsWindowRectMismatched(hwnd, clamped))
        {
            NativeMethods.SetWindowPos(
                hwnd,
                0,
                clamped.Left,
                clamped.Top,
                clamped.Width,
                clamped.Height,
                NativeMethods.SwpNoZOrder | NativeMethods.SwpNoActivate);
        }
    }

    internal static bool ShouldPromptPreRestore(WorkspaceRestorePlan plan)
        => plan.BrowserTabs.Count > 8 || plan.DesktopApps.Count > 2;

    internal static WorkspaceRestorePlan BuildWorkspaceRestorePlan(ContextClusterDetail detail)
    {
        var apps = new List<WorkspaceDesktopTarget>();
        var seenApps = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (RecallSnapshotRecord snap in detail.Snapshots)
        {
            if (ContextClusterEngine.IsBrowserApp(snap.ActiveAppName) ||
                string.IsNullOrWhiteSpace(snap.ActiveExePath))
            {
                continue;
            }

            string dedupKey = $"{snap.ActiveExePath}|{snap.ActiveDocPath ?? string.Empty}";
            if (!seenApps.Add(dedupKey))
            {
                continue;
            }

            apps.Add(new WorkspaceDesktopTarget(
                snap.ActiveAppName,
                snap.ActiveExePath,
                snap.ActiveWindowTitle,
                snap.ActiveDocPath));
        }

        string tsLabel = DateTimeOffset.FromUnixTimeMilliseconds(detail.Summary.StartedUtcMs)
            .ToLocalTime()
            .ToString("MMM dd HH:mm");

        return new WorkspaceRestorePlan(
            detail.Summary.Label,
            tsLabel,
            apps,
            detail.UniqueTabs);
    }

    internal enum AdaptivePaneRole
    {
        Editor,
        Browser,
        TerminalOrFiles,
        Secondary
    }

    internal static AdaptivePaneRole ClassifyPaneRole(string? appOrExeName)
    {
        if (string.IsNullOrWhiteSpace(appOrExeName))
        {
            return AdaptivePaneRole.Secondary;
        }

        string exe = Path.GetFileName(appOrExeName.Trim());
        if (WindowCapture.IsChromiumBrowserExecutable(exe) ||
            string.Equals(exe, "firefox.exe", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(exe, "brave.exe", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(exe, "vivaldi.exe", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(exe, "opera.exe", StringComparison.OrdinalIgnoreCase))
        {
            return AdaptivePaneRole.Browser;
        }

        if (string.Equals(exe, "explorer.exe", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(exe, "WindowsTerminal.exe", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(exe, "wt.exe", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(exe, "powershell.exe", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(exe, "pwsh.exe", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(exe, "cmd.exe", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(exe, "wezterm-gui.exe", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(exe, "alacritty.exe", StringComparison.OrdinalIgnoreCase))
        {
            return AdaptivePaneRole.TerminalOrFiles;
        }

        if (string.Equals(exe, "Code.exe", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(exe, "devenv.exe", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(exe, "rider64.exe", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(exe, "idea64.exe", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(exe, "pycharm64.exe", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(exe, "webstorm64.exe", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(exe, "cursor.exe", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(exe, "windsurf.exe", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(exe, "notepad++.exe", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(exe, "notepad.exe", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(exe, "obsidian.exe", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(exe, "sublime_text.exe", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(exe, "WINWORD.EXE", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(exe, "EXCEL.EXE", StringComparison.OrdinalIgnoreCase))
        {
            return AdaptivePaneRole.Editor;
        }

        return AdaptivePaneRole.Secondary;
    }

    internal static BoundsRect ComputeAdaptiveSnapBounds(
        RestoreLayoutPreset preset,
        MonitorWorkArea targetMonitor,
        int paneColumn,
        int paneSlotIndex,
        int paneSlotCount,
        bool hasBottomRightPane = false,
        BoundsRect? savedBounds = null,
        BoundsRect? sourceWorkArea = null)
    {
        BoundsRect work = targetMonitor.WorkArea;
        if (!work.IsValidSize)
        {
            return savedBounds ?? new BoundsRect(100, 80, 1024, 720);
        }

        if (preset == RestoreLayoutPreset.SavedPositions)
        {
            if (savedBounds is { IsValidSize: true })
            {
                (BoundsRect clamped, _) = ComputeMonitorClamp(savedBounds, new[] { targetMonitor });
                return clamped;
            }

            return work;
        }

        if (preset == RestoreLayoutPreset.ProportionalDpiScale)
        {
            if (savedBounds is not { IsValidSize: true })
            {
                return work;
            }

            BoundsRect src = sourceWorkArea is { IsValidSize: true } validSrc
                ? validSrc
                : InferReferenceWorkArea(new[] { savedBounds }, work);

            double scaleX = (double)work.Width / src.Width;
            double scaleY = (double)work.Height / src.Height;

            int scaledW = Math.Clamp((int)Math.Round(savedBounds.Width * scaleX), Math.Min(360, work.Width), work.Width);
            int scaledH = Math.Clamp((int)Math.Round(savedBounds.Height * scaleY), Math.Min(260, work.Height), work.Height);
            int rawLeft = work.Left + (int)Math.Round((savedBounds.Left - src.Left) * scaleX);
            int rawTop = work.Top + (int)Math.Round((savedBounds.Top - src.Top) * scaleY);
            int left = Math.Clamp(rawLeft, work.Left, Math.Max(work.Left, work.Right - scaledW));
            int top = Math.Clamp(rawTop, work.Top, Math.Max(work.Top, work.Bottom - scaledH));
            return new BoundsRect(left, top, scaledW, scaledH);
        }

        double leftRatio = preset == RestoreLayoutPreset.Split50_50 ? 0.50 : 0.60;
        int leftWidth = Math.Clamp((int)Math.Round(work.Width * leftRatio), 1, Math.Max(1, work.Width - 1));
        int rightWidth = Math.Max(1, work.Width - leftWidth);
        int rightLeft = work.Left + leftWidth;

        BoundsRect paneRect;
        if (paneColumn <= 0)
        {
            paneRect = new BoundsRect(work.Left, work.Top, leftWidth, work.Height);
        }
        else if (preset == RestoreLayoutPreset.FocusGrid3Pane && hasBottomRightPane)
        {
            int topHeight = Math.Clamp((int)Math.Round(work.Height * 0.55), 1, Math.Max(1, work.Height - 1));
            paneRect = paneColumn == 1
                ? new BoundsRect(rightLeft, work.Top, rightWidth, topHeight)
                : new BoundsRect(rightLeft, work.Top + topHeight, rightWidth, Math.Max(1, work.Height - topHeight));
        }
        else
        {
            paneRect = new BoundsRect(rightLeft, work.Top, rightWidth, work.Height);
        }

        int safeCount = Math.Max(1, paneSlotCount);
        int safeIdx = Math.Clamp(paneSlotIndex, 0, safeCount - 1);
        if (safeCount == 1)
        {
            return paneRect;
        }

        int sliceHeight = Math.Max(1, paneRect.Height / safeCount);
        int topPos = paneRect.Top + safeIdx * sliceHeight;
        int actualHeight = safeIdx == safeCount - 1
            ? Math.Max(1, paneRect.Bottom - topPos)
            : sliceHeight;

        return new BoundsRect(paneRect.Left, topPos, paneRect.Width, actualHeight);
    }

    internal static BoundsRect InferReferenceWorkArea(
        IReadOnlyList<BoundsRect> savedRects,
        BoundsRect fallbackWorkArea)
    {
        if (savedRects.Count == 0)
        {
            return fallbackWorkArea;
        }

        int minLeft = savedRects.Min(r => r.Left);
        int minTop = savedRects.Min(r => r.Top);
        int maxRight = savedRects.Max(r => r.Right);
        int maxBottom = savedRects.Max(r => r.Bottom);
        int spanW = Math.Max(1, maxRight - minLeft);
        int spanH = Math.Max(1, maxBottom - minTop);

        // If saved bounds fit cleanly within a single standard desktop box, infer origin-aligned monitor dimensions.
        int originLeft = minLeft >= 0 ? 0 : minLeft;
        int originTop = minTop >= 0 ? 0 : minTop;
        int refW = Math.Max(spanW, maxRight - originLeft);
        int refH = Math.Max(spanH, maxBottom - originTop);

        if (refW <= fallbackWorkArea.Width && refH <= fallbackWorkArea.Height)
        {
            return fallbackWorkArea;
        }

        return new BoundsRect(originLeft, originTop, refW, refH);
    }

    internal static SessionSnapshot ApplyAdaptiveLayoutToSnapshot(
        SessionSnapshot snapshot,
        RestoreLayoutPreset preset,
        IReadOnlyList<MonitorWorkArea> monitors,
        MonitorWorkArea? sourceMonitor = null)
    {
        if (preset == RestoreLayoutPreset.SavedPositions)
        {
            return snapshot;
        }

        MonitorWorkArea targetMonitor = SelectTargetMonitorForSnapshot(snapshot, monitors);

        var items = new List<(string Kind, int Index, int BrowserIndex, AdaptivePaneRole Role, BoundsRect SavedBounds)>();
        for (int i = 0; i < snapshot.Windows.Count; i++)
        {
            CapturedWindow w = snapshot.Windows[i];
            if (WindowCapture.IsExcludedProcessName(w.ExecutablePath))
            {
                continue;
            }

            items.Add(("win", i, -1, ClassifyPaneRole(w.ExecutablePath), w.NormalBounds));
        }

        for (int i = 0; i < snapshot.ExplorerWindows.Count; i++)
        {
            items.Add(("exp", i, -1, AdaptivePaneRole.TerminalOrFiles, snapshot.ExplorerWindows[i].NormalBounds));
        }

        if (snapshot.Browsers is { Count: > 0 })
        {
            for (int b = 0; b < snapshot.Browsers.Count; b++)
            {
                CapturedBrowserSession session = snapshot.Browsers[b];
                for (int w = 0; w < session.Windows.Count; w++)
                {
                    CapturedBrowserWindow bw = session.Windows[w];
                    items.Add(("browser", w, b, AdaptivePaneRole.Browser, new BoundsRect(bw.Left, bw.Top, bw.Width, bw.Height)));
                }
            }
        }

        if (items.Count == 0)
        {
            return snapshot;
        }

        BoundsRect? inferredSrc = sourceMonitor?.WorkArea
            ?? (preset == RestoreLayoutPreset.ProportionalDpiScale
                ? InferReferenceWorkArea(items.Select(x => x.SavedBounds).Where(b => b.IsValidSize).ToArray(), targetMonitor.WorkArea)
                : null);

        BoundsRect[] snapped = AssignAdaptiveBoundsForSequence(
            items.Select(x => (x.Role, x.SavedBounds)).ToArray(),
            preset,
            targetMonitor,
            inferredSrc);

        CapturedWindow[] newWindows = snapshot.Windows.ToArray();
        CapturedExplorerWindow[] newExplorers = snapshot.ExplorerWindows.ToArray();
        List<CapturedBrowserSession>? newBrowsers = snapshot.Browsers is null
            ? null
            : snapshot.Browsers.Select(s => s with { Windows = s.Windows.ToArray() }).ToList();

        for (int idx = 0; idx < items.Count; idx++)
        {
            BoundsRect rect = snapped[idx];
            var item = items[idx];
            if (item.Kind == "win")
            {
                newWindows[item.Index] = newWindows[item.Index] with
                {
                    NormalBounds = rect,
                    ShowCmd = NativeMethods.SwShowNormal
                };
            }
            else if (item.Kind == "exp")
            {
                newExplorers[item.Index] = newExplorers[item.Index] with
                {
                    NormalBounds = rect,
                    ShowCmd = NativeMethods.SwShowNormal
                };
            }
            else if (item.Kind == "browser" && newBrowsers is not null)
            {
                CapturedBrowserWindow[] bWins = (CapturedBrowserWindow[])newBrowsers[item.BrowserIndex].Windows;
                bWins[item.Index] = bWins[item.Index] with
                {
                    Left = rect.Left,
                    Top = rect.Top,
                    Width = rect.Width,
                    Height = rect.Height,
                    State = "normal"
                };
            }
        }

        return snapshot with
        {
            Windows = newWindows,
            ExplorerWindows = newExplorers,
            Browsers = newBrowsers
        };
    }

    internal static BoundsRect[] AssignAdaptiveBoundsForSequence(
        IReadOnlyList<(AdaptivePaneRole Role, BoundsRect SavedBounds)> items,
        RestoreLayoutPreset preset,
        MonitorWorkArea targetMonitor,
        BoundsRect? sourceWorkArea = null)
    {
        var results = new BoundsRect[items.Count];
        if (items.Count == 0)
        {
            return results;
        }

        if (preset == RestoreLayoutPreset.SavedPositions || preset == RestoreLayoutPreset.ProportionalDpiScale)
        {
            for (int i = 0; i < items.Count; i++)
            {
                results[i] = ComputeAdaptiveSnapBounds(
                    preset,
                    targetMonitor,
                    paneColumn: 0,
                    paneSlotIndex: 0,
                    paneSlotCount: 1,
                    savedBounds: items[i].SavedBounds,
                    sourceWorkArea: sourceWorkArea);
            }

            return results;
        }

        bool hasEditor = items.Any(x => x.Role == AdaptivePaneRole.Editor);
        bool hasBrowser = items.Any(x => x.Role == AdaptivePaneRole.Browser);

        int[] columns = new int[items.Count];
        for (int i = 0; i < items.Count; i++)
        {
            AdaptivePaneRole role = items[i].Role;
            if (preset == RestoreLayoutPreset.FocusGrid3Pane)
            {
                columns[i] = role switch
                {
                    AdaptivePaneRole.Editor => 0,
                    AdaptivePaneRole.Browser => 1,
                    _ => (!hasEditor && !hasBrowser) ? (i % 2) : (!hasEditor ? 0 : 2)
                };
            }
            else
            {
                // EditorBrowser60_40 or Split50_50
                columns[i] = role switch
                {
                    AdaptivePaneRole.Editor => 0,
                    AdaptivePaneRole.Browser => 1,
                    _ => hasEditor && !hasBrowser ? 1 : (!hasEditor && hasBrowser ? 0 : (hasBrowser ? 1 : (i % 2)))
                };
            }
        }

        bool hasBottomRight = preset == RestoreLayoutPreset.FocusGrid3Pane &&
                              columns.Any(c => c == 1) &&
                              columns.Any(c => c == 2);

        // If FocusGrid3Pane has column 2 without column 1, promote column 2 to top-right full height (handled by !hasBottomRight).
        for (int col = 0; col <= 2; col++)
        {
            List<int> colIndices = new();
            for (int i = 0; i < items.Count; i++)
            {
                if (columns[i] == col)
                {
                    colIndices.Add(i);
                }
            }

            for (int slot = 0; slot < colIndices.Count; slot++)
            {
                int itemIdx = colIndices[slot];
                results[itemIdx] = ComputeAdaptiveSnapBounds(
                    preset,
                    targetMonitor,
                    paneColumn: col,
                    paneSlotIndex: slot,
                    paneSlotCount: colIndices.Count,
                    hasBottomRightPane: hasBottomRight,
                    savedBounds: items[itemIdx].SavedBounds,
                    sourceWorkArea: sourceWorkArea);
            }
        }

        return results;
    }

    private static MonitorWorkArea SelectTargetMonitorForSnapshot(
        SessionSnapshot snapshot,
        IReadOnlyList<MonitorWorkArea> monitors)
    {
        if (monitors.Count == 0)
        {
            return new MonitorWorkArea(
                new BoundsRect(0, 0, 1920, 1080),
                new BoundsRect(0, 0, 1920, 1040),
                IsPrimary: true);
        }

        MonitorWorkArea primary = monitors.FirstOrDefault(m => m.IsPrimary) ?? monitors[0];
        if (snapshot.Windows.Count > 0 && snapshot.Windows[0].NormalBounds.IsValidSize)
        {
            (_, MonitorWorkArea best) = ComputeMonitorClamp(snapshot.Windows[0].NormalBounds, monitors);
            return best;
        }

        return primary;
    }

    internal static async Task<RestoreSummary> RestoreWorkspacePlanAsync(
        WorkspaceRestorePlan plan,
        BrowserBridgeServer? browserBridge = null,
        CancellationToken cancellationToken = default)
    {
        int appsLaunched = 0;
        int alreadyRunning = 0;
        int missing = 0;
        int browserRestored = 0;

        IReadOnlyList<MonitorWorkArea> monitors = WindowCapture.GetMonitorWorkAreas();
        MonitorWorkArea targetMonitor = monitors.FirstOrDefault(m => m.IsPrimary) ?? new MonitorWorkArea(
            new BoundsRect(0, 0, 1920, 1080),
            new BoundsRect(0, 0, 1920, 1040),
            IsPrimary: true);

        var roleItems = new List<(AdaptivePaneRole Role, BoundsRect SavedBounds)>();
        foreach (WorkspaceDesktopTarget app in plan.DesktopApps)
        {
            roleItems.Add((ClassifyPaneRole(app.ExePath), targetMonitor.WorkArea));
        }

        int browserRoleIndex = -1;
        if (plan.BrowserTabs.Count > 0)
        {
            browserRoleIndex = roleItems.Count;
            roleItems.Add((AdaptivePaneRole.Browser, new BoundsRect(100, 80, 1280, 840)));
        }

        BoundsRect[] snappedSlots = plan.LayoutPreset != RestoreLayoutPreset.SavedPositions
            ? AssignAdaptiveBoundsForSequence(roleItems, plan.LayoutPreset, targetMonitor)
            : Array.Empty<BoundsRect>();

        List<CapturedWindow> running = WindowCapture.CaptureWindows();
        var runningExeCounts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (CapturedWindow r in running)
        {
            if (!string.IsNullOrWhiteSpace(r.ExecutablePath))
            {
                string key = $"{r.ExecutablePath}|{r.Arguments ?? string.Empty}";
                runningExeCounts[key] = runningExeCounts.GetValueOrDefault(key) + 1;
            }
        }

        for (int appIdx = 0; appIdx < plan.DesktopApps.Count; appIdx++)
        {
            WorkspaceDesktopTarget app = plan.DesktopApps[appIdx];
            cancellationToken.ThrowIfCancellationRequested();

            string exactKey = $"{app.ExePath}|{app.DocPath ?? string.Empty}";
            if (runningExeCounts.GetValueOrDefault(exactKey) > 0)
            {
                alreadyRunning++;
                continue;
            }

            if (string.IsNullOrWhiteSpace(app.DocPath) &&
                running.Any(r => string.Equals(r.ExecutablePath, app.ExePath, StringComparison.OrdinalIgnoreCase)))
            {
                alreadyRunning++;
                continue;
            }

            if (!File.Exists(app.ExePath))
            {
                missing++;
                continue;
            }

            try
            {
                HashSet<nint>? beforeHwnds = plan.LayoutPreset != RestoreLayoutPreset.SavedPositions
                    ? CaptureCurrentAppHwnds(isBridgeBrowserOwned: null)
                    : null;

                var psi = new ProcessStartInfo(app.ExePath)
                {
                    UseShellExecute = false,
                    WorkingDirectory = Path.GetDirectoryName(app.ExePath) ?? string.Empty
                };

                if (!string.IsNullOrWhiteSpace(app.DocPath))
                {
                    if (File.Exists(app.DocPath) || Directory.Exists(app.DocPath))
                    {
                        psi.ArgumentList.Add(app.DocPath);
                    }
                    else
                    {
                        psi.Arguments = app.DocPath;
                    }
                }

                using Process? p = Process.Start(psi);
                if (p is not null)
                {
                    appsLaunched++;
                    if (beforeHwnds is not null && appIdx < snappedSlots.Length)
                    {
                        var dummy = new CapturedWindow(
                            app.ExePath,
                            app.DocPath,
                            false,
                            null,
                            snappedSlots[appIdx],
                            NativeMethods.SwShowNormal);
                        nint hwnd = WaitForNewAppWindow(GetSafeProcessId(p), dummy, beforeHwnds, isBridgeBrowserOwned: null, cancellationToken);
                        if (hwnd != 0)
                        {
                            ApplyWindowPlacementWithStabilize(hwnd, snappedSlots[appIdx], NativeMethods.SwShowNormal, monitors, cancellationToken);
                        }
                    }
                }
                else
                {
                    missing++;
                }
            }
            catch
            {
                missing++;
            }
        }

        if (plan.BrowserTabs.Count > 0 && browserBridge is not null)
        {
            var tabs = plan.BrowserTabs.Select((t, idx) => new CapturedBrowserTab(
                idx,
                t.Url,
                Active: t.IsActive || idx == 0,
                Pinned: false,
                ScrollX: 0,
                ScrollY: 0,
                Title: t.Title)).ToList();

            BoundsRect browserRect = browserRoleIndex >= 0 && browserRoleIndex < snappedSlots.Length
                ? snappedSlots[browserRoleIndex]
                : ComputeMonitorClamp(new BoundsRect(100, 80, 1280, 840), monitors).ClampedScreenBounds;

            var restoreWin = new CapturedBrowserWindow(
                browserRect.Left,
                browserRect.Top,
                browserRect.Width,
                browserRect.Height,
                "normal",
                tabs);
            browserRestored = await browserBridge.RestoreWorkspaceWithTabGroupAsync(
                [restoreWin],
                plan.TimestampLabel,
                useTabGroup: true,
                cancellationToken: cancellationToken).ConfigureAwait(false);
        }

        return new RestoreSummary(
            SnapshotFound: true,
            AppsRestored: appsLaunched,
            ExplorerRestored: 0,
            AlreadyRunningSkipped: alreadyRunning,
            MissingOrFailedSkipped: missing,
            RepositionSkippedOrElevated: 0,
            BrowserWindowsRestored: browserRestored);
    }
}
