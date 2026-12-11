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

        bool IsOwnedBridgeBrowser(string? executablePath)
        {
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
            if (IsOwnedBridgeBrowser(running.ExecutablePath))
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
                IsOwnedBridgeBrowser(saved.ExecutablePath))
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

    internal static async Task<RestoreSummary> RestoreAsync(
        SessionSnapshot snapshot,
        ExplorerCapture explorerCapture,
        BrowserBridgeServer? browserBridge = null,
        CancellationToken cancellationToken = default)
    {
        Func<string, bool>? isBridgeBrowserOwned = browserBridge is null
            ? null
            : browserBridge.IsBrowserConnected;

        Task<RestoreSummary> desktopTask = Task.Run(
            () => Restore(snapshot, explorerCapture, isBridgeBrowserOwned, cancellationToken),
            cancellationToken);

        if (browserBridge is null || snapshot.Browsers is null || snapshot.Browsers.Count == 0)
        {
            return await desktopTask.ConfigureAwait(false);
        }

        Task<int> browserTask = browserBridge.RestoreBrowsersAsync(snapshot.Browsers, cancellationToken);
        await Task.WhenAll(desktopTask, browserTask).ConfigureAwait(false);

        RestoreSummary desktopSummary = await desktopTask.ConfigureAwait(false);
        int browserWindowsRestored = await browserTask.ConfigureAwait(false);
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

        foreach (CapturedWindow window in windowsToLaunch)
        {
            cancellationToken.ThrowIfCancellationRequested();

            LaunchTarget? target = ResolveLaunchTarget(window);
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
}
