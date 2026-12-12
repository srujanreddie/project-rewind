using ProjectRewind.App;
using Xunit;

namespace ProjectRewind.Tests;

public sealed class Phase5AdaptiveLayoutTests : IDisposable
{
    private readonly string _tempDir = Path.Combine(
        Path.GetTempPath(),
        "ProjectRewindAdaptiveLayoutTests",
        Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
        {
            try
            {
                Directory.Delete(_tempDir, recursive: true);
            }
            catch
            {
                // Best-effort cleanup.
            }
        }
    }

    [Fact]
    public void ApplyAdaptiveLayout_EditorBrowser60_40_SplitsWithoutOverlapOnDesktopAndLaptop()
    {
        var laptopMonitor = new MonitorWorkArea(
            new BoundsRect(0, 0, 1366, 768),
            new BoundsRect(0, 0, 1366, 720),
            IsPrimary: true);

        var snapshot = new SessionSnapshot(
            DateTimeOffset.UtcNow,
            new[]
            {
                new CapturedWindow(@"C:\VSCode\Code.exe", null, false, null, new BoundsRect(50, 50, 1800, 1200), NativeMethods.SwShowMaximized)
            },
            Array.Empty<CapturedExplorerWindow>(),
            new[]
            {
                new CapturedBrowserSession("chrome", new[]
                {
                    new CapturedBrowserWindow(1900, 0, 1600, 1200, "maximized", new[]
                    {
                        new CapturedBrowserTab(0, "https://learn.microsoft.com", true, false, 0, 0, "Docs")
                    })
                })
            });

        SessionSnapshot snapped = SessionRestorer.ApplyAdaptiveLayoutToSnapshot(
            snapshot,
            RestoreLayoutPreset.EditorBrowser60_40,
            new[] { laptopMonitor });

        BoundsRect editorBounds = snapped.Windows[0].NormalBounds;
        CapturedBrowserWindow browserWin = snapped.Browsers![0].Windows[0];
        var browserBounds = new BoundsRect(browserWin.Left, browserWin.Top, browserWin.Width, browserWin.Height);

        Assert.Equal(NativeMethods.SwShowNormal, snapped.Windows[0].ShowCmd);
        Assert.Equal("normal", browserWin.State);
        Assert.Equal(0, editorBounds.Left);
        Assert.Equal(820, editorBounds.Width); // 60% of 1366
        Assert.Equal(720, editorBounds.Height);
        Assert.Equal(820, browserBounds.Left);
        Assert.Equal(546, browserBounds.Width); // remaining 40% of 1366
        Assert.Equal(720, browserBounds.Height);
        Assert.Equal(editorBounds.Right, browserBounds.Left);
    }

    [Fact]
    public void ApplyAdaptiveLayout_FocusGrid3Pane_TilesEditorBrowserAndTerminalZeroOverlap()
    {
        var monitor = new MonitorWorkArea(
            new BoundsRect(0, 0, 1920, 1080),
            new BoundsRect(0, 0, 1920, 1040),
            IsPrimary: true);

        var snapshot = new SessionSnapshot(
            DateTimeOffset.UtcNow,
            new[]
            {
                new CapturedWindow(@"C:\VSCode\Code.exe", null, false, null, new BoundsRect(0, 0, 800, 600), 1),
                new CapturedWindow(@"C:\Windows\System32\WindowsTerminal.exe", null, false, null, new BoundsRect(100, 100, 800, 600), 1)
            },
            Array.Empty<CapturedExplorerWindow>(),
            new[]
            {
                new CapturedBrowserSession("edge", new[]
                {
                    new CapturedBrowserWindow(50, 50, 900, 700, "normal", new[]
                    {
                        new CapturedBrowserTab(0, "https://github.com", true, false, 0, 0, "GitHub")
                    })
                })
            });

        SessionSnapshot snapped = SessionRestorer.ApplyAdaptiveLayoutToSnapshot(
            snapshot,
            RestoreLayoutPreset.FocusGrid3Pane,
            new[] { monitor });

        BoundsRect editor = snapped.Windows[0].NormalBounds;
        BoundsRect terminal = snapped.Windows[1].NormalBounds;
        CapturedBrowserWindow bw = snapped.Browsers![0].Windows[0];
        var browser = new BoundsRect(bw.Left, bw.Top, bw.Width, bw.Height);

        Assert.Equal(new BoundsRect(0, 0, 1152, 1040), editor);
        Assert.Equal(new BoundsRect(1152, 0, 768, 572), browser);
        Assert.Equal(new BoundsRect(1152, 572, 768, 468), terminal);
        Assert.Equal(browser.Bottom, terminal.Top);
        Assert.Equal(monitor.WorkArea.Right, terminal.Right);
        Assert.Equal(monitor.WorkArea.Bottom, terminal.Bottom);
    }

    [Fact]
    public void AssignAdaptiveBounds_Split50_50_SubdividesSharedPaneVerticallyWithoutOverlap()
    {
        var monitor = new MonitorWorkArea(
            new BoundsRect(0, 0, 1600, 900),
            new BoundsRect(0, 0, 1600, 860),
            IsPrimary: true);

        var items = new[]
        {
            (SessionRestorer.AdaptivePaneRole.Editor, new BoundsRect(0, 0, 1000, 800)),
            (SessionRestorer.AdaptivePaneRole.Browser, new BoundsRect(100, 0, 1000, 800)),
            (SessionRestorer.AdaptivePaneRole.Browser, new BoundsRect(200, 0, 1000, 800))
        };

        BoundsRect[] result = SessionRestorer.AssignAdaptiveBoundsForSequence(
            items,
            RestoreLayoutPreset.Split50_50,
            monitor);

        Assert.Equal(new BoundsRect(0, 0, 800, 860), result[0]);
        Assert.Equal(new BoundsRect(800, 0, 800, 430), result[1]);
        Assert.Equal(new BoundsRect(800, 430, 800, 430), result[2]);
    }

    [Fact]
    public void ApplyAdaptiveLayout_ProportionalDpiScale_FitsDesktopLayoutOntoSmallerLaptopScreen()
    {
        var desktopSource = new MonitorWorkArea(
            new BoundsRect(0, 0, 2560, 1440),
            new BoundsRect(0, 0, 2560, 1400),
            IsPrimary: true);
        var smallLaptopTarget = new MonitorWorkArea(
            new BoundsRect(0, 0, 1280, 720),
            new BoundsRect(0, 0, 1280, 700),
            IsPrimary: true);

        var snapshot = new SessionSnapshot(
            DateTimeOffset.UtcNow,
            new[]
            {
                new CapturedWindow(@"C:\VSCode\Code.exe", null, false, null, new BoundsRect(0, 0, 1536, 1400), 1),
                new CapturedWindow(@"C:\Windows\notepad.exe", null, false, null, new BoundsRect(1536, 0, 1024, 1400), 1)
            },
            Array.Empty<CapturedExplorerWindow>());

        SessionSnapshot scaled = SessionRestorer.ApplyAdaptiveLayoutToSnapshot(
            snapshot,
            RestoreLayoutPreset.ProportionalDpiScale,
            new[] { smallLaptopTarget },
            desktopSource);

        BoundsRect leftWin = scaled.Windows[0].NormalBounds;
        BoundsRect rightWin = scaled.Windows[1].NormalBounds;

        Assert.Equal(new BoundsRect(0, 0, 768, 700), leftWin);
        Assert.Equal(new BoundsRect(768, 0, 512, 700), rightWin);
        Assert.True(rightWin.Right <= smallLaptopTarget.WorkArea.Right);
        Assert.True(rightWin.Bottom <= smallLaptopTarget.WorkArea.Bottom);
    }

    [Fact]
    public void SettingsStore_RoundTripsAndValidatesLayoutPreset()
    {
        Directory.CreateDirectory(_tempDir);
        string settingsPath = Path.Combine(_tempDir, "settings.json");
        var store = new SettingsStore(settingsPath);

        var saved = new AppSettings(LayoutPreset: RestoreLayoutPreset.FocusGrid3Pane);
        store.Save(saved);

        AppSettings loaded = store.Load();
        Assert.Equal(RestoreLayoutPreset.FocusGrid3Pane, loaded.LayoutPreset);

        AppSettings normalizedInvalid = SettingsStore.Normalize(new AppSettings(LayoutPreset: (RestoreLayoutPreset)999));
        Assert.Equal(RestoreLayoutPreset.SavedPositions, normalizedInvalid.LayoutPreset);
    }
}
