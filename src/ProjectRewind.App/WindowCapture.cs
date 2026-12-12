using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Text;

namespace ProjectRewind.App;

internal static class WindowCapture
{
    private static readonly HashSet<string> ExcludedWindowClasses = new(StringComparer.OrdinalIgnoreCase)
    {
        "Progman",
        "WorkerW",
        "Shell_TrayWnd",
        "Shell_SecondaryTrayWnd",
        "XamlExplorerHostWindow",
        "ForegroundStaging",
        "MultitaskingViewFrame",
        "TaskListThumbnailWnd"
    };

    private static readonly HashSet<string> ExcludedRecallTitles = new(StringComparer.OrdinalIgnoreCase)
    {
        "Task Switching",
        "Program Manager",
        "Windows Input Experience",
        "Search"
    };

    private static readonly HashSet<string> ExplorerFolderClasses = new(StringComparer.OrdinalIgnoreCase)
    {
        "CabinetWClass",
        "ExploreWClass"
    };

    private static readonly HashSet<string> ExcludedShellHosts = new(StringComparer.OrdinalIgnoreCase)
    {
        "explorer.exe",
        "ShellExperienceHost.exe",
        "StartMenuExperienceHost.exe",
        "SearchHost.exe",
        "SearchApp.exe",
        "TextInputHost.exe",
        "LockApp.exe",
        "Widgets.exe",
        "WidgetService.exe",
        "ScreenClippingHost.exe",
        "CrossDeviceResume.exe",
        "dwm.exe",
        "sihost.exe",
        "taskhostw.exe",
        "ctfmon.exe"
    };

    internal static string? GetBridgeBrowserName(string? executablePathOrName)
    {
        if (string.IsNullOrWhiteSpace(executablePathOrName))
        {
            return null;
        }

        string fileName = Path.GetFileName(executablePathOrName);
        if (string.Equals(fileName, "chrome.exe", StringComparison.OrdinalIgnoreCase))
        {
            return "chrome";
        }

        if (string.Equals(fileName, "msedge.exe", StringComparison.OrdinalIgnoreCase))
        {
            return "edge";
        }

        if (string.Equals(fileName, "brave.exe", StringComparison.OrdinalIgnoreCase))
        {
            return "brave";
        }

        if (string.Equals(fileName, "vivaldi.exe", StringComparison.OrdinalIgnoreCase))
        {
            return "vivaldi";
        }

        if (string.Equals(fileName, "opera.exe", StringComparison.OrdinalIgnoreCase))
        {
            return "opera";
        }

        return null;
    }

    internal static bool IsChromiumBrowserExecutable(string? executablePathOrName)
    {
        if (string.IsNullOrWhiteSpace(executablePathOrName))
        {
            return false;
        }

        string fileName = Path.GetFileName(executablePathOrName);
        return string.Equals(fileName, "chrome.exe", StringComparison.OrdinalIgnoreCase) ||
               string.Equals(fileName, "msedge.exe", StringComparison.OrdinalIgnoreCase) ||
               string.Equals(fileName, "brave.exe", StringComparison.OrdinalIgnoreCase) ||
               string.Equals(fileName, "vivaldi.exe", StringComparison.OrdinalIgnoreCase) ||
               string.Equals(fileName, "opera.exe", StringComparison.OrdinalIgnoreCase) ||
               string.Equals(fileName, "arc.exe", StringComparison.OrdinalIgnoreCase);
    }

    internal static bool IsExcludedProcessName(string? executablePathOrName)
    {
        if (string.IsNullOrWhiteSpace(executablePathOrName))
        {
            return true;
        }

        string fileName = Path.GetFileName(executablePathOrName);
        return ExcludedShellHosts.Contains(fileName);
    }

    internal static bool ShouldIncludeWindow(
        WindowCandidate candidate,
        Func<string, bool>? isBridgeBrowserOwned = null)
    {
        if (!candidate.IsVisible || candidate.CloakedFlags != 0)
        {
            return false;
        }

        if (candidate.ProcessId == 0 || candidate.ProcessId == candidate.CurrentProcessId)
        {
            return false;
        }

        if ((candidate.ExStyle & NativeMethods.WsExToolWindow) != 0)
        {
            return false;
        }

        if (candidate.HasOwner && (candidate.ExStyle & NativeMethods.WsExAppWindow) == 0)
        {
            return false;
        }

        if (!candidate.WindowRect.IsValidSize)
        {
            return false;
        }

        if (ExcludedWindowClasses.Contains(candidate.ClassName))
        {
            return false;
        }

        if (IsExcludedProcessName(candidate.ExecutablePath))
        {
            return false;
        }

        if (isBridgeBrowserOwned is not null &&
            GetBridgeBrowserName(candidate.ExecutablePath) is string bridgeName &&
            isBridgeBrowserOwned(bridgeName))
        {
            return false;
        }

        return true;
    }

    internal static string? SanitizeCapturedArguments(string? args)
    {
        if (string.IsNullOrWhiteSpace(args))
        {
            return null;
        }

        var tokens = new List<string>();
        int i = 0;
        int len = args.Length;

        while (i < len)
        {
            while (i < len && char.IsWhiteSpace(args[i]))
            {
                i++;
            }

            if (i >= len)
            {
                break;
            }

            int start = i;
            bool inQuotes = false;
            while (i < len)
            {
                char ch = args[i];
                if (ch == '"')
                {
                    inQuotes = !inQuotes;
                }
                else if (!inQuotes && char.IsWhiteSpace(ch))
                {
                    break;
                }

                i++;
            }

            string token = args[start..i];
            if (!IsTransientInternalFlag(token))
            {
                tokens.Add(token);
            }
        }

        return tokens.Count == 0 ? null : string.Join(' ', tokens);
    }

    private static bool IsTransientInternalFlag(string token)
    {
        string unquoted = token.Trim('"');
        return unquoted.StartsWith("-ServerName:", StringComparison.OrdinalIgnoreCase) ||
               unquoted.Equals("-Embedding", StringComparison.OrdinalIgnoreCase) ||
               unquoted.StartsWith("--mojo-platform-channel-handle=", StringComparison.OrdinalIgnoreCase) ||
               unquoted.Equals("--squirrel-firstrun", StringComparison.OrdinalIgnoreCase) ||
               unquoted.Equals("--enable-crashpad", StringComparison.OrdinalIgnoreCase) ||
               unquoted.StartsWith("--original-process-start-time=", StringComparison.OrdinalIgnoreCase) ||
               unquoted.StartsWith("--type=", StringComparison.OrdinalIgnoreCase);
    }

    internal static string? ExtractArguments(string? commandLine, string? executablePath = null)
    {
        if (string.IsNullOrWhiteSpace(commandLine))
        {
            return null;
        }

        ReadOnlySpan<char> span = commandLine.AsSpan().Trim();
        if (span.IsEmpty)
        {
            return null;
        }

        if (!string.IsNullOrWhiteSpace(executablePath))
        {
            string trimmedExe = executablePath.Trim();
            string quotedExe = $"\"{trimmedExe}\"";
            if (span.StartsWith(quotedExe, StringComparison.OrdinalIgnoreCase) &&
                (span.Length == quotedExe.Length || char.IsWhiteSpace(span[quotedExe.Length])))
            {
                ReadOnlySpan<char> afterQuoted = span[quotedExe.Length..].TrimStart();
                return afterQuoted.IsEmpty ? null : afterQuoted.ToString();
            }

            if (span.StartsWith(trimmedExe, StringComparison.OrdinalIgnoreCase) &&
                (span.Length == trimmedExe.Length || char.IsWhiteSpace(span[trimmedExe.Length])))
            {
                ReadOnlySpan<char> afterUnquoted = span[trimmedExe.Length..].TrimStart();
                return afterUnquoted.IsEmpty ? null : afterUnquoted.ToString();
            }
        }

        int idx = 0;
        if (span[0] == '"')
        {
            idx = 1;
            while (idx < span.Length && span[idx] != '"')
            {
                idx++;
            }

            if (idx < span.Length && span[idx] == '"')
            {
                idx++;
            }
        }
        else
        {
            while (idx < span.Length && !char.IsWhiteSpace(span[idx]))
            {
                idx++;
            }
        }

        ReadOnlySpan<char> remainder = idx < span.Length ? span[idx..].TrimStart() : ReadOnlySpan<char>.Empty;
        return remainder.IsEmpty ? null : remainder.ToString();
    }

    internal static bool IsWindowCloaked(nint hwnd)
    {
        int hr = NativeMethods.DwmGetWindowAttribute(hwnd, NativeMethods.DwmwaCloaked, out uint cloaked, sizeof(uint));
        return hr == 0 && cloaked != 0;
    }

    internal static int NormalizeShowCmd(uint showCmd)
    {
        return showCmd switch
        {
            NativeMethods.SwShowMinimized or NativeMethods.SwMinimize or NativeMethods.SwShowMinNoActive => NativeMethods.SwShowMinimized,
            NativeMethods.SwShowMaximized => NativeMethods.SwShowMaximized,
            _ => NativeMethods.SwShowNormal
        };
    }

    internal static BoundsRect WorkspaceToScreenBounds(
        NativeMethods.RECT rcNormalPosition,
        NativeMethods.RECT rcMonitor,
        NativeMethods.RECT rcWork)
    {
        int offsetX = rcWork.Left - rcMonitor.Left;
        int offsetY = rcWork.Top - rcMonitor.Top;
        return new BoundsRect(
            rcNormalPosition.Left + offsetX,
            rcNormalPosition.Top + offsetY,
            rcNormalPosition.Width,
            rcNormalPosition.Height);
    }

    internal static NativeMethods.RECT ScreenToWorkspaceRect(BoundsRect screenBounds, MonitorWorkArea monitor)
    {
        int offsetX = monitor.WorkArea.Left - monitor.MonitorBounds.Left;
        int offsetY = monitor.WorkArea.Top - monitor.MonitorBounds.Top;
        return new NativeMethods.RECT
        {
            Left = screenBounds.Left - offsetX,
            Top = screenBounds.Top - offsetY,
            Right = screenBounds.Right - offsetX,
            Bottom = screenBounds.Bottom - offsetY
        };
    }

    internal static bool TryGetWindowPlacementBounds(nint hwnd, out BoundsRect normalBounds, out int showCmd)
    {
        normalBounds = default!;
        showCmd = NativeMethods.SwShowNormal;

        var wp = new NativeMethods.WINDOWPLACEMENT
        {
            length = (uint)Marshal.SizeOf<NativeMethods.WINDOWPLACEMENT>()
        };

        if (!NativeMethods.GetWindowPlacement(hwnd, ref wp) || wp.showCmd == 0)
        {
            return false;
        }

        showCmd = NormalizeShowCmd(wp.showCmd);
        NativeMethods.RECT rc = wp.rcNormalPosition;
        if (rc.Width <= 0 || rc.Height <= 0)
        {
            return false;
        }

        nint hMonitor = showCmd == NativeMethods.SwShowNormal
            ? NativeMethods.MonitorFromWindow(hwnd, NativeMethods.MonitorDefaultToNearest)
            : NativeMethods.MonitorFromRect(ref rc, NativeMethods.MonitorDefaultToNearest);

        if (hMonitor == 0)
        {
            hMonitor = NativeMethods.MonitorFromRect(ref rc, NativeMethods.MonitorDefaultToNearest);
        }

        var mi = new NativeMethods.MONITORINFO { cbSize = (uint)Marshal.SizeOf<NativeMethods.MONITORINFO>() };
        if (hMonitor != 0 && NativeMethods.GetMonitorInfo(hMonitor, ref mi))
        {
            normalBounds = WorkspaceToScreenBounds(rc, mi.rcMonitor, mi.rcWork);
        }
        else
        {
            normalBounds = new BoundsRect(rc.Left, rc.Top, rc.Width, rc.Height);
        }

        return normalBounds.IsValidSize;
    }

    internal static IReadOnlyList<MonitorWorkArea> GetMonitorWorkAreas()
    {
        var monitors = new List<MonitorWorkArea>();
        NativeMethods.EnumDisplayMonitors(
            0,
            0,
            (nint hMonitor, nint hdcMonitor, ref NativeMethods.RECT lprcMonitor, nint dwData) =>
            {
                var mi = new NativeMethods.MONITORINFO { cbSize = (uint)Marshal.SizeOf<NativeMethods.MONITORINFO>() };
                if (NativeMethods.GetMonitorInfo(hMonitor, ref mi))
                {
                    monitors.Add(new MonitorWorkArea(
                        new BoundsRect(mi.rcMonitor.Left, mi.rcMonitor.Top, mi.rcMonitor.Width, mi.rcMonitor.Height),
                        new BoundsRect(mi.rcWork.Left, mi.rcWork.Top, mi.rcWork.Width, mi.rcWork.Height),
                        (mi.dwFlags & NativeMethods.MonitorInfoPrimary) != 0));
                }

                return true;
            },
            0);

        return monitors;
    }

    internal static List<CapturedWindow> CaptureWindows(
        Func<string, bool>? isBridgeBrowserOwned = null,
        bool resolveExternalAppState = true,
        bool allowDiskRecentScan = true)
    {
        var results = new List<CapturedWindow>();
        uint currentPid = (uint)Environment.ProcessId;
        var classBuf = new char[256];
        IReadOnlyList<RecentEntry> recentEntries = resolveExternalAppState
            ? InAppStateResolver.LoadRecentEntries(allowDiskScan: allowDiskRecentScan)
            : Array.Empty<RecentEntry>();

        NativeMethods.EnumWindows((nint hwnd, nint lParam) =>
        {
            if (!NativeMethods.IsWindowVisible(hwnd) || IsWindowCloaked(hwnd))
            {
                return true;
            }

            NativeMethods.GetWindowThreadProcessId(hwnd, out uint pid);
            if (pid == 0 || pid == currentPid)
            {
                return true;
            }

            long exStyle = NativeMethods.GetWindowLongPtr(hwnd, NativeMethods.GwlExStyle).ToInt64();
            bool hasOwner = NativeMethods.GetWindow(hwnd, NativeMethods.GwOwner) != 0;
            if ((exStyle & NativeMethods.WsExToolWindow) != 0 ||
                (hasOwner && (exStyle & NativeMethods.WsExAppWindow) == 0))
            {
                return true;
            }

            if (!NativeMethods.GetWindowRect(hwnd, out NativeMethods.RECT rect) ||
                rect.Width <= 0 ||
                rect.Height <= 0)
            {
                return true;
            }

            int classLen = NativeMethods.GetClassName(hwnd, classBuf, classBuf.Length);
            string className = classLen > 0 ? new string(classBuf, 0, classLen) : string.Empty;
            if (ExcludedWindowClasses.Contains(className))
            {
                return true;
            }

            nint hLimited = NativeMethods.OpenProcess(NativeMethods.ProcessQueryLimitedInformation, false, pid);
            if (hLimited == 0)
            {
                return true;
            }

            string? exePath;
            string? aumid;
            try
            {
                exePath = TryQueryProcessImagePath(hLimited);
                var candidate = new WindowCandidate(
                    pid,
                    currentPid,
                    true,
                    0,
                    exStyle,
                    hasOwner,
                    new BoundsRect(rect.Left, rect.Top, rect.Width, rect.Height),
                    className,
                    exePath);

                if (!ShouldIncludeWindow(candidate, isBridgeBrowserOwned) || string.IsNullOrWhiteSpace(exePath))
                {
                    return true;
                }

                aumid = TryGetProcessAumid(hLimited);
            }
            finally
            {
                NativeMethods.CloseHandle(hLimited);
            }

            bool isFrameHost = string.Equals(
                Path.GetFileName(exePath),
                "ApplicationFrameHost.exe",
                StringComparison.OrdinalIgnoreCase);

            if (isFrameHost)
            {
                if (!TryResolveFrameHostChild(hwnd, pid, out string? childExePath, out string? childAumid) ||
                    string.IsNullOrWhiteSpace(childAumid))
                {
                    return true;
                }

                if (!TryGetWindowPlacementBounds(hwnd, out BoundsRect frameBounds, out int frameShowCmd))
                {
                    return true;
                }

                string targetExe = childExePath ?? exePath;
                string? frameTitle = TryGetWindowTitle(hwnd);
                string? frameArgs = resolveExternalAppState
                    ? InAppStateResolver.ResolveMissingArguments(targetExe, frameTitle, null, recentEntries: recentEntries)
                    : null;

                results.Add(new CapturedWindow(
                    targetExe,
                    Arguments: frameArgs,
                    CommandLineUnavailable: false,
                    Aumid: childAumid,
                    frameBounds,
                    frameShowCmd,
                    frameTitle)
                {
                    Hwnd = hwnd
                });
                return true;
            }

            if (!TryGetWindowPlacementBounds(hwnd, out BoundsRect normalBounds, out int showCmd))
            {
                return true;
            }

            string? commandLine = TryReadProcessCommandLine(pid, out bool accessDenied);
            string? args = accessDenied ? null : SanitizeCapturedArguments(ExtractArguments(commandLine, exePath));
            string? windowTitle = TryGetWindowTitle(hwnd);
            if (resolveExternalAppState)
            {
                args = InAppStateResolver.ResolveMissingArguments(exePath, windowTitle, args, recentEntries: recentEntries);
            }

            results.Add(new CapturedWindow(
                exePath,
                args,
                accessDenied && args is null,
                aumid,
                normalBounds,
                showCmd,
                windowTitle)
            {
                Hwnd = hwnd
            });

            return true;
        }, 0);

        return results;
    }

    internal static bool IsNoiseRecallTitle(string? title)
    {
        if (string.IsNullOrWhiteSpace(title))
        {
            return true;
        }

        return ExcludedRecallTitles.Contains(title.Trim());
    }

    internal static ForegroundWindowSample? TryInspectForegroundWindow(nint hwnd)
    {
        if (hwnd == 0 || !NativeMethods.IsWindowVisible(hwnd) || IsWindowCloaked(hwnd))
        {
            return null;
        }

        NativeMethods.GetWindowThreadProcessId(hwnd, out uint pid);
        if (pid == 0 || pid == (uint)Environment.ProcessId)
        {
            return null;
        }

        long exStyle = NativeMethods.GetWindowLongPtr(hwnd, NativeMethods.GwlExStyle).ToInt64();
        if ((exStyle & NativeMethods.WsExToolWindow) != 0)
        {
            return null;
        }

        char[] classBuf = new char[256];
        int classLen = NativeMethods.GetClassName(hwnd, classBuf, classBuf.Length);
        string className = classLen > 0 ? new string(classBuf, 0, classLen) : string.Empty;
        if (ExcludedWindowClasses.Contains(className))
        {
            return null;
        }

        string? title = TryGetWindowTitle(hwnd);
        if (IsNoiseRecallTitle(title))
        {
            return null;
        }

        nint hLimited = NativeMethods.OpenProcess(NativeMethods.ProcessQueryLimitedInformation, false, pid);
        if (hLimited == 0)
        {
            return null;
        }

        string? exePath;
        string? aumid;
        try
        {
            exePath = TryQueryProcessImagePath(hLimited);
            if (string.IsNullOrWhiteSpace(exePath))
            {
                return null;
            }

            string fileName = Path.GetFileName(exePath);
            bool isExplorerFolder = string.Equals(fileName, "explorer.exe", StringComparison.OrdinalIgnoreCase) &&
                                    ExplorerFolderClasses.Contains(className);
            if (!isExplorerFolder && ExcludedShellHosts.Contains(fileName))
            {
                return null;
            }

            aumid = TryGetProcessAumid(hLimited);
        }
        finally
        {
            NativeMethods.CloseHandle(hLimited);
        }

        bool isFrameHost = string.Equals(
            Path.GetFileName(exePath),
            "ApplicationFrameHost.exe",
            StringComparison.OrdinalIgnoreCase);

        if (isFrameHost &&
            TryResolveFrameHostChild(hwnd, pid, out string? childExePath, out string? childAumid) &&
            !string.IsNullOrWhiteSpace(childExePath))
        {
            exePath = childExePath;
            aumid ??= childAumid;
        }

        string? docPath = InAppStateResolver.ResolveMissingArguments(
            exePath,
            title,
            existingArgs: null,
            recentEntries: Array.Empty<RecentEntry>());

        return new ForegroundWindowSample(
            hwnd,
            pid,
            Path.GetFileName(exePath!),
            exePath,
            title!,
            docPath,
            aumid);
    }

    internal static (string AppName, string? ExePath, string WindowTitle, bool IsOwnProcess)? TryInspectClipboardOwnerWindow(nint hwnd)
    {
        if (hwnd == 0)
        {
            return null;
        }

        NativeMethods.GetWindowThreadProcessId(hwnd, out uint pid);
        if (pid == 0)
        {
            return null;
        }

        if (pid == (uint)Environment.ProcessId)
        {
            return ("ProjectRewind", null, "ProjectRewind", true);
        }

        nint hLimited = NativeMethods.OpenProcess(NativeMethods.ProcessQueryLimitedInformation, false, pid);
        if (hLimited == 0)
        {
            return null;
        }

        try
        {
            string? exePath = TryQueryProcessImagePath(hLimited);
            if (string.IsNullOrWhiteSpace(exePath))
            {
                return null;
            }

            string title = TryGetWindowTitle(hwnd) ?? string.Empty;
            return (Path.GetFileName(exePath), exePath, title, false);
        }
        finally
        {
            NativeMethods.CloseHandle(hLimited);
        }
    }

    internal static bool HasChildProcessId(nint parentHwnd, uint targetPid)
    {
        if (parentHwnd == 0 || targetPid == 0)
        {
            return false;
        }

        bool found = false;
        NativeMethods.EnumChildWindows(parentHwnd, (nint childHwnd, nint lParam) =>
        {
            NativeMethods.GetWindowThreadProcessId(childHwnd, out uint childPid);
            if (childPid == targetPid)
            {
                found = true;
                return false;
            }

            return true;
        }, 0);

        return found;
    }

    internal static string? TryGetWindowTitle(nint hwnd)
    {
        if (hwnd == 0)
        {
            return null;
        }

        int len = NativeMethods.GetWindowTextLength(hwnd);
        if (len <= 0)
        {
            return null;
        }

        char[] buf = new char[Math.Min(len + 1, 2048)];
        int copied = NativeMethods.GetWindowText(hwnd, buf, buf.Length);
        return copied > 0 ? new string(buf, 0, copied).Trim() : null;
    }

    private static bool TryResolveFrameHostChild(
        nint frameHwnd,
        uint framePid,
        out string? childExePath,
        out string? childAumid)
    {
        string? foundExe = null;
        string? foundAumid = null;
        bool found = false;

        NativeMethods.EnumChildWindows(frameHwnd, (nint childHwnd, nint lParam) =>
        {
            NativeMethods.GetWindowThreadProcessId(childHwnd, out uint childPid);
            if (childPid == 0 || childPid == framePid)
            {
                return true;
            }

            nint hChild = NativeMethods.OpenProcess(NativeMethods.ProcessQueryLimitedInformation, false, childPid);
            if (hChild == 0)
            {
                return true;
            }

            try
            {
                string? exe = TryQueryProcessImagePath(hChild);
                string? aumid = TryGetProcessAumid(hChild);
                if (!string.IsNullOrWhiteSpace(aumid))
                {
                    foundExe = exe;
                    foundAumid = aumid;
                    found = true;
                    return false;
                }
            }
            finally
            {
                NativeMethods.CloseHandle(hChild);
            }

            return true;
        }, 0);

        childExePath = foundExe;
        childAumid = foundAumid;
        return found;
    }

    internal static string? TryGetExecutablePathForPid(uint pid)
    {
        nint hProcess = NativeMethods.OpenProcess(NativeMethods.ProcessQueryLimitedInformation, false, pid);
        if (hProcess == 0)
        {
            return null;
        }

        try
        {
            return TryQueryProcessImagePath(hProcess);
        }
        finally
        {
            NativeMethods.CloseHandle(hProcess);
        }
    }

    internal static string? TryGetAumidForPid(uint pid)
    {
        nint hProcess = NativeMethods.OpenProcess(NativeMethods.ProcessQueryLimitedInformation, false, pid);
        if (hProcess == 0)
        {
            return null;
        }

        try
        {
            return TryGetProcessAumid(hProcess);
        }
        finally
        {
            NativeMethods.CloseHandle(hProcess);
        }
    }

    private static string? TryQueryProcessImagePath(nint hProcess)
    {
        char[] buf = new char[1024];
        uint size = (uint)buf.Length;
        if (!NativeMethods.QueryFullProcessImageName(hProcess, 0, buf, ref size))
        {
            if (Marshal.GetLastWin32Error() == NativeMethods.ErrorInsufficientBuffer)
            {
                buf = new char[32768];
                size = (uint)buf.Length;
                if (!NativeMethods.QueryFullProcessImageName(hProcess, 0, buf, ref size))
                {
                    return null;
                }
            }
            else
            {
                return null;
            }
        }

        return size > 0 ? new string(buf, 0, (int)size) : null;
    }

    private static string? TryGetProcessAumid(nint hProcess)
    {
        uint length = 0;
        int rc = NativeMethods.GetApplicationUserModelId(hProcess, ref length, Array.Empty<char>());
        if (rc != NativeMethods.ErrorInsufficientBuffer || length == 0 || length > 512)
        {
            return null;
        }

        char[] buf = new char[length];
        rc = NativeMethods.GetApplicationUserModelId(hProcess, ref length, buf);
        if (rc != 0 || length <= 1)
        {
            return null;
        }

        return new string(buf, 0, (int)length - 1).TrimEnd('\0');
    }

    private static string? TryReadProcessCommandLine(uint pid, out bool accessDenied)
    {
        accessDenied = false;
        nint hProcess = NativeMethods.OpenProcess(
            NativeMethods.ProcessQueryLimitedInformation | NativeMethods.ProcessVmRead,
            false,
            pid);

        if (hProcess == 0)
        {
            accessDenied = Marshal.GetLastWin32Error() == NativeMethods.ErrorAccessDenied;
            return null;
        }

        try
        {
            bool isWow64_32Bit = false;
            if (NativeMethods.IsWow64Process2(hProcess, out ushort processMachine, out _))
            {
                isWow64_32Bit = processMachine is NativeMethods.ImageFileMachineI386 or NativeMethods.ImageFileMachineArmNt;
            }

            return isWow64_32Bit ? ReadWow64CommandLine(hProcess) : ReadNative64CommandLine(hProcess);
        }
        finally
        {
            NativeMethods.CloseHandle(hProcess);
        }
    }

    private static string? ReadNative64CommandLine(nint hProcess)
    {
        int status = NativeMethods.NtQueryInformationProcess(
            hProcess,
            NativeMethods.ProcessBasicInformationClass,
            out NativeMethods.PROCESS_BASIC_INFORMATION pbi,
            Marshal.SizeOf<NativeMethods.PROCESS_BASIC_INFORMATION>(),
            out _);

        if (status != 0 || pbi.PebBaseAddress == 0)
        {
            return null;
        }

        // PEB64.ProcessParameters is at offset 0x20.
        if (!TryReadPointer64(hProcess, pbi.PebBaseAddress + 0x20, out nint processParameters) || processParameters == 0)
        {
            return null;
        }

        // RTL_USER_PROCESS_PARAMETERS64.CommandLine (UNICODE_STRING64: 16 bytes) is at offset 0x70.
        byte[] unicodeStringBuf = new byte[16];
        if (!NativeMethods.ReadProcessMemory(hProcess, processParameters + 0x70, unicodeStringBuf, unicodeStringBuf.Length, out nint read) ||
            read < 16)
        {
            return null;
        }

        ushort length = BinaryPrimitives.ReadUInt16LittleEndian(unicodeStringBuf.AsSpan(0, 2));
        ulong bufferAddr = BinaryPrimitives.ReadUInt64LittleEndian(unicodeStringBuf.AsSpan(8, 8));
        return ReadRemoteUnicodeString(hProcess, (nint)bufferAddr, length);
    }

    private static string? ReadWow64CommandLine(nint hProcess)
    {
        int status = NativeMethods.NtQueryInformationProcess(
            hProcess,
            NativeMethods.ProcessWow64InformationClass,
            out nint peb32,
            nint.Size,
            out _);

        if (status != 0 || peb32 == 0)
        {
            return null;
        }

        // PEB32.ProcessParameters is at offset 0x10 (4 bytes).
        byte[] ptrBuf = new byte[4];
        if (!NativeMethods.ReadProcessMemory(hProcess, peb32 + 0x10, ptrBuf, 4, out nint read) || read < 4)
        {
            return null;
        }

        uint processParameters32 = BinaryPrimitives.ReadUInt32LittleEndian(ptrBuf);
        if (processParameters32 == 0)
        {
            return null;
        }

        // RTL_USER_PROCESS_PARAMETERS32.CommandLine (UNICODE_STRING32: 8 bytes) is at offset 0x40.
        byte[] unicodeStringBuf = new byte[8];
        if (!NativeMethods.ReadProcessMemory(hProcess, (nint)(processParameters32 + 0x40), unicodeStringBuf, 8, out read) ||
            read < 8)
        {
            return null;
        }

        ushort length = BinaryPrimitives.ReadUInt16LittleEndian(unicodeStringBuf.AsSpan(0, 2));
        uint bufferAddr = BinaryPrimitives.ReadUInt32LittleEndian(unicodeStringBuf.AsSpan(4, 4));
        return ReadRemoteUnicodeString(hProcess, (nint)bufferAddr, length);
    }

    private static bool TryReadPointer64(nint hProcess, nint address, out nint value)
    {
        value = 0;
        byte[] buf = new byte[8];
        if (!NativeMethods.ReadProcessMemory(hProcess, address, buf, 8, out nint read) || read < 8)
        {
            return false;
        }

        value = (nint)BinaryPrimitives.ReadInt64LittleEndian(buf);
        return true;
    }

    private static string? ReadRemoteUnicodeString(nint hProcess, nint bufferAddress, ushort byteLength)
    {
        if (bufferAddress == 0 || byteLength == 0 || (byteLength & 1) != 0 || byteLength > 65534)
        {
            return null;
        }

        byte[] bytes = new byte[byteLength];
        if (!NativeMethods.ReadProcessMemory(hProcess, bufferAddress, bytes, byteLength, out nint read) || read < byteLength)
        {
            return null;
        }

        return Encoding.Unicode.GetString(bytes).TrimEnd('\0');
    }
}
