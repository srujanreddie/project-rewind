using System.Text;
using ProjectRewind.App;
using Xunit;

namespace ProjectRewind.Tests;

public sealed class SettingsAndWorkspaceTests : IDisposable
{
    private readonly string _tempDir = Path.Combine(
        Path.GetTempPath(),
        "ProjectRewindSettingsWorkspaceTests",
        Guid.NewGuid().ToString("N"));

    public SettingsAndWorkspaceTests()
    {
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
        {
            Directory.Delete(_tempDir, recursive: true);
        }
    }

    [Fact]
    public void SettingsStore_DefaultsTo10SecondsRoundTripsAndHandlesCorruptOrInvalidValues()
    {
        string settingsPath = Path.Combine(_tempDir, "settings.json");
        var store = new SettingsStore(settingsPath);

        AppSettings defaults = store.Load();
        Assert.True(defaults.AutoSaveEnabled);
        Assert.Equal(10, defaults.AutoSaveIntervalSeconds);
        Assert.True(defaults.MinimizeToTrayOnClose);

        var custom = new AppSettings(AutoSaveEnabled: false, AutoSaveIntervalSeconds: 60, MinimizeToTrayOnClose: false);
        store.Save(custom);
        Assert.Empty(Directory.GetFiles(_tempDir, "*.tmp"));
        Assert.Equal(custom, store.Load());

        // Unsupported interval normalizes to 10s
        File.WriteAllText(settingsPath, "{\"autoSaveEnabled\":true,\"autoSaveIntervalSeconds\":0,\"minimizeToTrayOnClose\":false}");
        AppSettings normalized = store.Load();
        Assert.True(normalized.AutoSaveEnabled);
        Assert.Equal(10, normalized.AutoSaveIntervalSeconds);
        Assert.False(normalized.MinimizeToTrayOnClose);

        // Corrupt JSON falls back safely to defaults
        File.WriteAllText(settingsPath, "{corrupt");
        AppSettings fallback = store.Load();
        Assert.True(fallback.AutoSaveEnabled);
        Assert.Equal(10, fallback.AutoSaveIntervalSeconds);
    }

    [Fact]
    public void NamedWorkspaces_SaveEncryptRenameDeleteAndStayIsolatedFromAutoSave()
    {
        string snapshotPath = Path.Combine(_tempDir, "snapshot.json");
        var store = new SnapshotStore(snapshotPath);

        const string secretProjectPath = @"C:\Users\Demo\SecretWorkspace\Plan.docx";
        var workSnap = new SessionSnapshot(
            DateTimeOffset.UtcNow,
            [
                new CapturedWindow(
                    @"C:\Tools\Code.exe",
                    $"\"{secretProjectPath}\"",
                    false,
                    null,
                    new BoundsRect(10, 20, 1200, 800),
                    NativeMethods.SwShowNormal,
                    WindowTitle: "Plan.docx - SecretWorkspace - Visual Studio Code")
            ],
            [new CapturedExplorerWindow(@"C:\Users\Demo\SecretWorkspace", new BoundsRect(50, 50, 900, 600), NativeMethods.SwShowNormal)]);

        NamedWorkspace saved = store.SaveWorkspace("Coding Work", workSnap);
        Assert.Equal("Coding Work", saved.Name);
        Assert.True(Directory.Exists(store.WorkspacesDirectory));

        string[] files = Directory.GetFiles(store.WorkspacesDirectory, "*.json");
        Assert.Single(files);

        string encryptedDiskText = File.ReadAllText(files[0], Encoding.UTF8);
        Assert.DoesNotContain("Coding Work", encryptedDiskText, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(secretProjectPath, encryptedDiskText, StringComparison.OrdinalIgnoreCase);

        // Simulate 10s auto-save overwriting snapshot.json — must NOT affect saved workspaces
        var autoSnap = new SessionSnapshot(
            DateTimeOffset.UtcNow.AddSeconds(10),
            [new CapturedWindow(@"C:\Windows\notepad.exe", null, false, null, new BoundsRect(0, 0, 500, 400), NativeMethods.SwShowNormal, "Untitled - Notepad")],
            []);
        Assert.True(store.SaveIfChanged(autoSnap));

        IReadOnlyList<NamedWorkspace> listed = store.ListWorkspaces();
        Assert.Single(listed);
        Assert.Equal("Coding Work", listed[0].Name);
        Assert.Equal(workSnap.Windows, listed[0].Snapshot.Windows);
        Assert.Equal(workSnap.ExplorerWindows, listed[0].Snapshot.ExplorerWindows);

        NamedWorkspace? renamed = store.RenameWorkspace(saved.Id, "Study");
        Assert.NotNull(renamed);
        Assert.Equal("Study", renamed.Name);
        Assert.Equal("Study", store.ListWorkspaces()[0].Name);

        Assert.Throws<ArgumentException>(() => store.DeleteWorkspace("../escape"));
        Assert.True(store.DeleteWorkspace(saved.Id));
        Assert.Empty(store.ListWorkspaces());
    }

    [Fact]
    public void BuildFilteredSnapshot_KeepsOnlyCheckedAppsExplorersAndBrowserTabsWithValidActiveIndex()
    {
        var bounds = new BoundsRect(0, 0, 800, 600);
        var win0 = new CapturedWindow(@"C:\Tools\a.exe", null, false, null, bounds, NativeMethods.SwShowNormal, "A");
        var win1 = new CapturedWindow(@"C:\Tools\b.exe", null, false, null, bounds, NativeMethods.SwShowNormal, "B");
        var exp0 = new CapturedExplorerWindow(@"C:\FolderA", bounds, NativeMethods.SwShowNormal);
        var exp1 = new CapturedExplorerWindow(@"C:\FolderB", bounds, NativeMethods.SwShowNormal);

        var tab0 = new CapturedBrowserTab(0, "https://one.example", Active: true, Pinned: true, 0, 100);
        var tab1 = new CapturedBrowserTab(1, "https://two.example", Active: false, Pinned: false, 0, 250);
        var tab2 = new CapturedBrowserTab(2, "https://three.example", Active: false, Pinned: false, 0, 0);

        var source = new SessionSnapshot(
            DateTimeOffset.UtcNow,
            [win0, win1],
            [exp0, exp1],
            [
                new CapturedBrowserSession(
                    "chrome",
                    [
                        new CapturedBrowserWindow(0, 0, 1000, 700, "normal", [tab0, tab1]),
                        new CapturedBrowserWindow(50, 50, 1000, 700, "normal", [tab2])
                    ])
            ]);

        SessionSnapshot filtered = SessionRestorer.BuildFilteredSnapshot(
            source,
            selectedWindowIndices: new HashSet<int> { 1 },
            selectedExplorerIndices: new HashSet<int> { 0 },
            selectedBrowserTabs: new HashSet<(int, int, int)> { (0, 0, 1) });

        Assert.Equal([win1], filtered.Windows);
        Assert.Equal([exp0], filtered.ExplorerWindows);
        Assert.NotNull(filtered.Browsers);
        Assert.Single(filtered.Browsers);
        Assert.Single(filtered.Browsers[0].Windows);

        CapturedBrowserTab keptTab = Assert.Single(filtered.Browsers[0].Windows[0].Tabs);
        Assert.Equal(0, keptTab.Index);
        Assert.Equal("https://two.example", keptTab.Url);
        Assert.True(keptTab.Active);
    }
}
