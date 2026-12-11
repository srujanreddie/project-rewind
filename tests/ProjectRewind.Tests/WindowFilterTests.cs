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
    public void ShouldIncludeWindow_AcceptsNormalAppAndOwnedAppWindow()
    {
        Assert.True(WindowCapture.ShouldIncludeWindow(CreateValidCandidate()));
        Assert.True(WindowCapture.ShouldIncludeWindow(CreateValidCandidate() with
        {
            HasOwner = true,
            ExStyle = NativeMethods.WsExAppWindow
        }));
    }

    [Fact]
    public void ShouldIncludeWindow_RejectsOwnPidToolWindowOwnedPopupZeroRectCloakedAndShellOrBrowsers()
    {
        WindowCandidate valid = CreateValidCandidate();

        Assert.False(WindowCapture.ShouldIncludeWindow(valid with { ProcessId = valid.CurrentProcessId }));
        Assert.False(WindowCapture.ShouldIncludeWindow(valid with { ExStyle = NativeMethods.WsExToolWindow }));
        Assert.False(WindowCapture.ShouldIncludeWindow(valid with { HasOwner = true, ExStyle = 0 }));
        Assert.False(WindowCapture.ShouldIncludeWindow(valid with { WindowRect = new BoundsRect(10, 10, 0, 0) }));
        Assert.False(WindowCapture.ShouldIncludeWindow(valid with { CloakedFlags = 1 }));
        Assert.False(WindowCapture.ShouldIncludeWindow(valid with { ClassName = "Progman" }));
        Assert.False(WindowCapture.ShouldIncludeWindow(valid with { ClassName = "Shell_TrayWnd" }));
        Assert.False(WindowCapture.ShouldIncludeWindow(valid with { ExecutablePath = @"C:\Windows\System32\ApplicationFrameHost.exe" }));
        Assert.False(WindowCapture.ShouldIncludeWindow(valid with { ExecutablePath = @"C:\Windows\SystemApps\ShellExperienceHost_cw5n1h2txyewy\ShellExperienceHost.exe" }));
        Assert.False(WindowCapture.ShouldIncludeWindow(valid with { ExecutablePath = @"C:\Windows\explorer.exe" }));
        Assert.False(WindowCapture.ShouldIncludeWindow(valid with { ExecutablePath = @"C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe" }));
        Assert.False(WindowCapture.ShouldIncludeWindow(valid with { ExecutablePath = @"C:\Program Files\Google\Chrome\Application\chrome.exe" }));
        Assert.False(WindowCapture.ShouldIncludeWindow(valid with { ExecutablePath = @"C:\Program Files\Mozilla Firefox\firefox.exe" }));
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
    public void ResolveLaunchTarget_HandlesWindowsAppsAliasThenAumidFallbackAndDesktopApps()
    {
        const string localAppData = @"C:\Users\Demo\AppData\Local";
        const string windowsAppsNotepad = @"C:\Program Files\WindowsApps\Microsoft.WindowsNotepad_11.2401_x64__8wekyb3d8bbwe\Notepad\Notepad.exe";
        string expectedAlias = Path.Combine(localAppData, "Microsoft", "WindowsApps", "Notepad.exe");

        var uwpNotepad = new CapturedWindow(
            ExecutablePath: windowsAppsNotepad,
            Arguments: @"C:\temp\notes.txt",
            CommandLineUnavailable: false,
            Aumid: "Microsoft.WindowsNotepad_8wekyb3d8bbwe!App",
            NormalBounds: new BoundsRect(0, 0, 800, 600),
            ShowCmd: NativeMethods.SwShowNormal);

        LaunchTarget? aliasTarget = SessionRestorer.ResolveLaunchTarget(
            uwpNotepad,
            fileExists: path => string.Equals(path, expectedAlias, StringComparison.OrdinalIgnoreCase),
            localAppData: localAppData);

        Assert.NotNull(aliasTarget);
        Assert.Equal(expectedAlias, aliasTarget.FileName);
        Assert.Equal(@"C:\temp\notes.txt", aliasTarget.Arguments);
        Assert.True(aliasTarget.UseShellExecute);

        LaunchTarget? aumidTarget = SessionRestorer.ResolveLaunchTarget(
            uwpNotepad,
            fileExists: _ => false,
            localAppData: localAppData);

        Assert.NotNull(aumidTarget);
        Assert.Equal("explorer.exe", aumidTarget.FileName);
        Assert.Equal(@"shell:AppsFolder\Microsoft.WindowsNotepad_8wekyb3d8bbwe!App", aumidTarget.Arguments);
        Assert.True(aumidTarget.UseShellExecute);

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

        var runningWindows = new List<CapturedWindow>
        {
            appA,
            new(@"C:\Program Files\Google\Chrome\Application\chrome.exe", null, false, null, bounds, NativeMethods.SwShowNormal)
        };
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
