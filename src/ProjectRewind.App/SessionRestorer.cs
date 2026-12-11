using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace ProjectRewind.App;

internal static class SessionRestorer
{
    private const int HwndWaitTimeoutMs = 8000;
    private const int PollIntervalMs = 100;
    private const int ErrorElevationRequired = 740;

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

            if (!string.IsNullOrWhiteSpace(window.Aumid))
            {
                return new LaunchTarget("explorer.exe", $"shell:AppsFolder\\{window.Aumid}", UseShellExecute: true, WorkingDirectory: null);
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
        IReadOnlyList<CapturedExplorerWindow> runningExplorers)
    {
        int skipped = 0;

        var runningWindowCounts = new Dictionary<(string Identity, string Args), int>();
        foreach (CapturedWindow running in runningWindows)
        {
            if (WindowCapture.IsBrowserProcessName(running.ExecutablePath))
            {
                continue;
            }

            var key = BuildWindowMatchKey(running);
            runningWindowCounts[key] = runningWindowCounts.GetValueOrDefault(key) + 1;
        }

        var windowsToLaunch = new List<CapturedWindow>();
        foreach (CapturedWindow saved in snapshot.Windows)
        {
            if (WindowCapture.IsExcludedProcessName(saved.ExecutablePath))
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
        RestoreSummary desktopSummary = Restore(snapshot, explorerCapture, cancellationToken);
        if (browserBridge is null || snapshot.Browsers is null || snapshot.Browsers.Count == 0)
        {
            return desktopSummary;
        }

        int browserWindowsRestored = await browserBridge
            .RestoreBrowsersAsync(snapshot.Browsers, cancellationToken)
            .ConfigureAwait(false);

        return desktopSummary with { BrowserWindowsRestored = browserWindowsRestored };
    }

    internal static RestoreSummary Restore(
        SessionSnapshot snapshot,
        ExplorerCapture explorerCapture,
        CancellationToken cancellationToken = default)
    {
        List<CapturedWindow> runningWindows = WindowCapture.CaptureWindows();
        IReadOnlyList<CapturedExplorerWindow> runningExplorers = explorerCapture.CaptureExplorerWindows(1500);

        (IReadOnlyList<CapturedWindow> windowsToLaunch,
         IReadOnlyList<CapturedExplorerWindow> explorersToLaunch,
         int alreadyRunningSkipped) = ComputePendingLaunches(snapshot, runningWindows, runningExplorers);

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

            HashSet<nint> beforeHwnds = CaptureCurrentAppHwnds();
            Process? started = TryStartProcess(target);
            if (started is null)
            {
                missingOrFailed++;
                continue;
            }

            try
            {
                nint hwnd = WaitForNewAppWindow(started, window, beforeHwnds, cancellationToken);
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
                started.Dispose();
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
        catch (Win32Exception ex) when (!target.UseShellExecute && ex.NativeErrorCode != NativeMethods.ErrorAccessDenied && ex.NativeErrorCode != ErrorElevationRequired)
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

    private static HashSet<nint> CaptureCurrentAppHwnds()
        => WindowCapture.CaptureWindows()
            .Select(w => w.Hwnd)
            .Where(h => h != 0)
            .ToHashSet();

    private static nint WaitForNewAppWindow(
        Process startedProc,
        CapturedWindow target,
        HashSet<nint> beforeHwnds,
        CancellationToken cancellationToken)
    {
        int startedPid;
        try
        {
            startedPid = startedProc.Id;
        }
        catch
        {
            startedPid = -1;
        }

        string expectedFileName = Path.GetFileName(target.ExecutablePath);
        var sw = Stopwatch.StartNew();

        while (sw.ElapsedMilliseconds < HwndWaitTimeoutMs)
        {
            cancellationToken.ThrowIfCancellationRequested();

            List<CapturedWindow> current = WindowCapture.CaptureWindows();
            foreach (CapturedWindow candidate in current)
            {
                if (candidate.Hwnd == 0 || beforeHwnds.Contains(candidate.Hwnd))
                {
                    continue;
                }

                _ = NativeMethods.GetWindowThreadProcessId(candidate.Hwnd, out uint pid);
                if (startedPid > 0 && pid == (uint)startedPid)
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

        // Re-apply once briefly if the target window overrides its initial frame on startup (e.g. WinUI3 Notepad).
        cancellationToken.ThrowIfCancellationRequested();
        Thread.Sleep(150);
        if (WindowCapture.TryGetWindowPlacementBounds(hwnd, out BoundsRect actual, out int actualShowCmd))
        {
            (BoundsRect clamped, _) = ComputeMonitorClamp(savedScreenBounds, monitors);
            if (actual != clamped || actualShowCmd != WindowCapture.NormalizeShowCmd((uint)showCmd))
            {
                NativeMethods.SetWindowPlacement(hwnd, ref wp);
            }
        }

        return true;
    }
}
