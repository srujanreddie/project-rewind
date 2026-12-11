using ProjectRewind.App;
using Xunit;

namespace ProjectRewind.Tests;

public sealed class WindowFilterTests
{
    private static WindowCandidate CreateValidCandidate() => new(
        ProcessId: 4242,
        CurrentProcessId: 1000,
        IsVisible: true,
        CloakedFlags: 0,
        ExStyle: 0,
        HasOwner: false,
        WindowRect: new BoundsRect(100, 100, 800, 600),
        ClassName: "Notepad",
        ExecutablePath: @"C:\Tools\MyApp.exe");

    [Fact]
    public void ShouldIncludeWindow_AcceptsNormalAppsThirdPartyBrowsersUwpFramesAndUnownedBridgeBrowsers()
    {
        WindowCandidate valid = CreateValidCandidate();

        Assert.True(WindowCapture.ShouldIncludeWindow(valid));
        Assert.True(WindowCapture.ShouldIncludeWindow(valid with
        {
            HasOwner = true,
            ExStyle = NativeMethods.WsExAppWindow
        }));

        Assert.True(WindowCapture.ShouldIncludeWindow(valid with { ExecutablePath = @"C:\Windows\System32\ApplicationFrameHost.exe" }));
        Assert.True(WindowCapture.ShouldIncludeWindow(valid with { ExecutablePath = @"C:\Program Files\Mozilla Firefox\firefox.exe" }));
        Assert.True(WindowCapture.ShouldIncludeWindow(valid with { ExecutablePath = @"C:\Program Files\BraveSoftware\Brave-Browser\Application\brave.exe" }));
        Assert.True(WindowCapture.ShouldIncludeWindow(valid with { ExecutablePath = @"C:\Users\Demo\AppData\Local\Programs\Opera\opera.exe" }));
        Assert.True(WindowCapture.ShouldIncludeWindow(valid with { ExecutablePath = @"C:\Users\Demo\AppData\Local\Vivaldi\Application\vivaldi.exe" }));
        Assert.True(WindowCapture.ShouldIncludeWindow(valid with { ExecutablePath = @"C:\Users\Demo\AppData\Local\Arc\Application\arc.exe" }));

        WindowCandidate chrome = valid with { ExecutablePath = @"C:\Program Files\Google\Chrome\Application\chrome.exe" };
        WindowCandidate edge = valid with { ExecutablePath = @"C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe" };

        Assert.True(WindowCapture.ShouldIncludeWindow(chrome));
        Assert.True(WindowCapture.ShouldIncludeWindow(edge));
        Assert.True(WindowCapture.ShouldIncludeWindow(chrome, _ => false));
        Assert.True(WindowCapture.ShouldIncludeWindow(edge, _ => false));
    }

    [Fact]
    public void ShouldIncludeWindow_RejectsOwnPidToolWindowOwnedPopupZeroRectCloakedShellAndBridgeOwnedBrowsers()
    {
        WindowCandidate valid = CreateValidCandidate();

        Assert.False(WindowCapture.ShouldIncludeWindow(valid with { ProcessId = valid.CurrentProcessId }));
        Assert.False(WindowCapture.ShouldIncludeWindow(valid with { ExStyle = NativeMethods.WsExToolWindow }));
        Assert.False(WindowCapture.ShouldIncludeWindow(valid with { HasOwner = true, ExStyle = 0 }));
        Assert.False(WindowCapture.ShouldIncludeWindow(valid with { WindowRect = new BoundsRect(10, 10, 0, 0) }));
        Assert.False(WindowCapture.ShouldIncludeWindow(valid with { CloakedFlags = 1 }));
        Assert.False(WindowCapture.ShouldIncludeWindow(valid with { ClassName = "Progman" }));
        Assert.False(WindowCapture.ShouldIncludeWindow(valid with { ClassName = "Shell_TrayWnd" }));
        Assert.False(WindowCapture.ShouldIncludeWindow(valid with { ExecutablePath = @"C:\Windows\SystemApps\ShellExperienceHost_cw5n1h2txyewy\ShellExperienceHost.exe" }));
        Assert.False(WindowCapture.ShouldIncludeWindow(valid with { ExecutablePath = @"C:\Windows\explorer.exe" }));

        WindowCandidate chrome = valid with { ExecutablePath = @"C:\Program Files\Google\Chrome\Application\chrome.exe" };
        WindowCandidate edge = valid with { ExecutablePath = @"C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe" };

        Assert.False(WindowCapture.ShouldIncludeWindow(chrome, b => b == "chrome"));
        Assert.False(WindowCapture.ShouldIncludeWindow(edge, b => b == "edge"));
        Assert.True(WindowCapture.ShouldIncludeWindow(chrome, b => b == "edge"));
    }

    [Theory]
    [InlineData("\"C:\\Program Files\\App\\app.exe\" --open \"doc.txt\"", @"C:\Program Files\App\app.exe", "--open \"doc.txt\"")]
    [InlineData("C:\\Tools\\app.exe --fast --port=8080", @"C:\Tools\app.exe", "--fast --port=8080")]
    [InlineData("\"C:\\Tools\\app.exe\"", @"C:\Tools\app.exe", null)]
    [InlineData("C:\\Tools\\app.exe   ", @"C:\Tools\app.exe", null)]
    [InlineData(null, null, null)]
    public void ExtractArguments_ParsesQuotedUnquotedEmptyAndNull(string? cmdLine, string? exePath, string? expected)
    {
        Assert.Equal(expected, WindowCapture.ExtractArguments(cmdLine, exePath));
    }

    [Fact]
    public void SanitizeCapturedArguments_StripsTransientFlagsAndPreservesUserArguments()
    {
        const string dirtyArgs =
            "-ServerName:App.AppX123.mca -Embedding --mojo-platform-channel-handle=42 " +
            "\"C:\\Projects\\My App\" --squirrel-firstrun --enable-crashpad " +
            "--original-process-start-time=999 --type=renderer --new-window";

        Assert.Equal(
            "\"C:\\Projects\\My App\" --new-window",
            WindowCapture.SanitizeCapturedArguments(dirtyArgs));

        Assert.Null(WindowCapture.SanitizeCapturedArguments("-ServerName:App.AppX123.mca -Embedding --enable-crashpad"));
        Assert.Null(WindowCapture.SanitizeCapturedArguments("   "));
        Assert.Null(WindowCapture.SanitizeCapturedArguments(null));
    }

    [Fact]
    public void ResolveLaunchTarget_UsesAliasOnlyWithArgsOtherwiseActivatesByAumidAndResolvesDesktopApps()
    {
        const string localAppData = @"C:\Users\Demo\AppData\Local";
        const string windowsAppsNotepad = @"C:\Program Files\WindowsApps\Microsoft.WindowsNotepad_11.2401_x64__8wekyb3d8bbwe\Notepad\Notepad.exe";
        string expectedAlias = Path.Combine(localAppData, "Microsoft", "WindowsApps", "Notepad.exe");

        var uwpWithArgs = new CapturedWindow(
            ExecutablePath: windowsAppsNotepad,
            Arguments: @"C:\temp\notes.txt",
            CommandLineUnavailable: false,
            Aumid: "Microsoft.WindowsNotepad_8wekyb3d8bbwe!App",
            NormalBounds: new BoundsRect(0, 0, 800, 600),
            ShowCmd: NativeMethods.SwShowNormal);

        LaunchTarget? aliasTarget = SessionRestorer.ResolveLaunchTarget(
            uwpWithArgs,
            fileExists: path => string.Equals(path, expectedAlias, StringComparison.OrdinalIgnoreCase),
            localAppData: localAppData);

        Assert.NotNull(aliasTarget);
        Assert.Equal(expectedAlias, aliasTarget.FileName);
        Assert.Equal(@"C:\temp\notes.txt", aliasTarget.Arguments);
        Assert.True(aliasTarget.UseShellExecute);
        Assert.False(aliasTarget.UseActivationManager);

        LaunchTarget? missingAliasTarget = SessionRestorer.ResolveLaunchTarget(
            uwpWithArgs,
            fileExists: _ => false,
            localAppData: localAppData);

        Assert.NotNull(missingAliasTarget);
        Assert.True(missingAliasTarget.UseActivationManager);
        Assert.Equal(uwpWithArgs.Aumid, missingAliasTarget.Aumid);
        Assert.False(missingAliasTarget.UseShellExecute);

        LaunchTarget? emptyArgsUwpTarget = SessionRestorer.ResolveLaunchTarget(
            uwpWithArgs with { Arguments = null },
            fileExists: path => string.Equals(path, expectedAlias, StringComparison.OrdinalIgnoreCase),
            localAppData: localAppData);

        Assert.NotNull(emptyArgsUwpTarget);
        Assert.True(emptyArgsUwpTarget.UseActivationManager);
        Assert.Equal(uwpWithArgs.Aumid, emptyArgsUwpTarget.Aumid);
        Assert.False(emptyArgsUwpTarget.UseShellExecute);

        var desktopApp = new CapturedWindow(
            ExecutablePath: @"C:\Tools\Code\editor.exe",
            Arguments: "--new-window",
            CommandLineUnavailable: false,
            Aumid: null,
            NormalBounds: new BoundsRect(0, 0, 800, 600),
            ShowCmd: NativeMethods.SwShowNormal);

        LaunchTarget? desktopTarget = SessionRestorer.ResolveLaunchTarget(
            desktopApp,
            fileExists: path => string.Equals(path, desktopApp.ExecutablePath, StringComparison.OrdinalIgnoreCase),
            localAppData: localAppData);

        Assert.NotNull(desktopTarget);
        Assert.Equal(desktopApp.ExecutablePath, desktopTarget.FileName);
        Assert.Equal("--new-window", desktopTarget.Arguments);
        Assert.False(desktopTarget.UseShellExecute);
        Assert.False(desktopTarget.UseActivationManager);
        Assert.Equal(@"C:\Tools\Code", desktopTarget.WorkingDirectory);
    }

    [Fact]
    public void ComputePendingLaunches_SubtractsRunningAppsAndSkipsOpenExplorerPaths()
    {
        var bounds = new BoundsRect(0, 0, 800, 600);
        var appA = new CapturedWindow(@"C:\Tools\app.exe", "--one", false, null, bounds, NativeMethods.SwShowNormal);
        var appB = new CapturedWindow(@"C:\Tools\app.exe", "--two", false, null, bounds, NativeMethods.SwShowNormal);

        var snapshot = new SessionSnapshot(
            DateTimeOffset.UtcNow,
            Windows: [appA, appA, appB],
            ExplorerWindows:
            [
                new CapturedExplorerWindow(@"C:\Projects\Demo\", bounds, NativeMethods.SwShowNormal),
                new CapturedExplorerWindow(@"C:\Projects\Other", bounds, NativeMethods.SwShowNormal)
            ]);

        var runningWindows = new List<CapturedWindow> { appA };
        var runningExplorers = new List<CapturedExplorerWindow>
        {
            new(@"c:\projects\demo", bounds, NativeMethods.SwShowNormal)
        };

        (IReadOnlyList<CapturedWindow> windowsToLaunch,
         IReadOnlyList<CapturedExplorerWindow> explorersToLaunch,
         int skipped) = SessionRestorer.ComputePendingLaunches(snapshot, runningWindows, runningExplorers);

        Assert.Equal(2, skipped);
        Assert.Equal([appA, appB], windowsToLaunch);
        Assert.Single(explorersToLaunch);
        Assert.Equal(@"C:\Projects\Other", explorersToLaunch[0].FolderPath);
    }

    [Fact]
    public void ComputePendingLaunches_ExcludesBridgeOwnedChromeWhileKeepingThirdPartyBrowsers()
    {
        var bounds = new BoundsRect(0, 0, 800, 600);
        var chrome = new CapturedWindow(@"C:\Program Files\Google\Chrome\Application\chrome.exe", null, false, null, bounds, NativeMethods.SwShowNormal);
        var brave = new CapturedWindow(@"C:\Program Files\BraveSoftware\Brave-Browser\Application\brave.exe", null, false, null, bounds, NativeMethods.SwShowNormal);
        var firefox = new CapturedWindow(@"C:\Program Files\Mozilla Firefox\firefox.exe", null, false, null, bounds, NativeMethods.SwShowNormal);

        var chromeBridgeSession = new CapturedBrowserSession(
            "chrome",
            [new CapturedBrowserWindow(0, 0, 1000, 700, "normal", [new CapturedBrowserTab(0, "https://example.com", true, false, 0, 0)])]);

        var snapOwnedBySnapshot = new SessionSnapshot(
            DateTimeOffset.UtcNow,
            Windows: [chrome, brave, firefox],
            ExplorerWindows: [],
            Browsers: [chromeBridgeSession]);

        (IReadOnlyList<CapturedWindow> fromSnapshotBrowsers, _, _) = SessionRestorer.ComputePendingLaunches(
            snapOwnedBySnapshot,
            runningWindows: [],
            runningExplorers: []);
        Assert.Equal([brave, firefox], fromSnapshotBrowsers);

        var snapOwnedByPredicate = snapOwnedBySnapshot with { Browsers = null };
        (IReadOnlyList<CapturedWindow> fromPredicate, _, _) = SessionRestorer.ComputePendingLaunches(
            snapOwnedByPredicate,
            runningWindows: [],
            runningExplorers: [],
            isBridgeBrowserOwned: browser => browser == "chrome");
        Assert.Equal([brave, firefox], fromPredicate);

        var firefoxSession = new CapturedBrowserSession(
            "firefox",
            [new CapturedBrowserWindow(0, 0, 1000, 700, "normal", [new CapturedBrowserTab(0, "https://mozilla.org", true, false, 0, 0)])]);
        var snapOwnedByFirefoxSession = snapOwnedBySnapshot with { Browsers = [chromeBridgeSession, firefoxSession] };
        (IReadOnlyList<CapturedWindow> withFirefoxOwned, _, _) = SessionRestorer.ComputePendingLaunches(
            snapOwnedByFirefoxSession,
            runningWindows: [],
            runningExplorers: []);
        Assert.Equal([brave], withFirefoxOwned);
    }

    [Theory]
    [InlineData("file:///C:/Users/Test/My%20Folder", @"C:\Users\Test\My Folder")]
    [InlineData("shell:::{20D04FE0-3AEA-1069-A2D8-08002B30309D}", null)]
    [InlineData("https://example.com", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void TryParseFileUriToPath_ParsesFileUrisAndRejectsVirtualOrNonFileUris(string? uri, string? expected)
    {
        Assert.Equal(expected, ExplorerCapture.TryParseFileUriToPath(uri));
    }

    [Theory]
    [InlineData(new[] { "chrome-extension://abcdefghijklmnop/" }, true)]
    [InlineData(new[] { "extension://abcdefghijklmnop/", "--parent-window=0" }, true)]
    [InlineData(new[] { "--minimized" }, false)]
    [InlineData(new string[0], false)]
    public void IsNativeMessagingInvocation_DetectsBrowserExtensionOrigins(string[] args, bool expected)
    {
        Assert.Equal(expected, Program.IsNativeMessagingInvocation(args));
    }
}
