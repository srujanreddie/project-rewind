using System.Text.Json;
using Microsoft.Data.Sqlite;
using ProjectRewind.App;
using Xunit;

namespace ProjectRewind.Tests;

public sealed class Phase2ContextAndExtensionSyncTests : IDisposable
{
    private readonly string _tempDir = Path.Combine(
        Path.GetTempPath(),
        "ProjectRewindPhase2Tests",
        Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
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
    public void ContextClusters_LinkDesktopAppAndBrowserWithin90s_AndMergeReturnWithin10Minutes()
    {
        Directory.CreateDirectory(_tempDir);
        string dbPath = Path.Combine(_tempDir, "clusters.db");
        var store = new SqliteRecallStore(dbPath);
        store.Initialize(seedDefaultPrivacyRules: false);
        store.Initialize(seedDefaultPrivacyRules: false); // Verify v2 migration idempotency

        long t0 = 1_765_481_400_000;

        // 1) Coding in VS Code
        store.RecordSnapshotOrIncrementDwell(
            t0,
            "Code.exe",
            "main.cpp - ProjectRewind - Visual Studio Code",
            @"C:\VSCode\Code.exe",
            @"C:\work\ProjectRewind",
            idleDurationMs: 0,
            tabs: Array.Empty<RecallTabEntry>(),
            elapsedDwellMs: 60_000);

        // 2) Switch to Chrome cppreference 45s later -> links into VS Code cluster
        store.RecordSnapshotOrIncrementDwell(
            t0 + 45_000,
            "chrome.exe",
            "std::vector - cppreference.com",
            @"C:\Chrome\chrome.exe",
            null,
            idleDurationMs: 0,
            tabs:
            [
                new RecallTabEntry(1, 0, "https://en.cppreference.com/w/cpp/container/vector", "https://en.cppreference.com/w/cpp/container/vector", "std::vector", "en.cppreference.com", true, 20_000),
                new RecallTabEntry(1, 1, "https://stackoverflow.com/questions/123", "https://stackoverflow.com/questions/123", "Linker error", "stackoverflow.com", false, 5_000)
            ],
            elapsedDwellMs: 25_000);

        // 3) Return to VS Code 4 minutes later (within 10m merge window) -> same cluster!
        store.RecordSnapshotOrIncrementDwell(
            t0 + 240_000,
            "Code.exe",
            "linker.cpp - ProjectRewind - Visual Studio Code",
            @"C:\VSCode\Code.exe",
            @"C:\work\ProjectRewind",
            idleDurationMs: 0,
            tabs:
            [
                new RecallTabEntry(1, 0, "https://en.cppreference.com/w/cpp/container/vector", "https://en.cppreference.com/w/cpp/container/vector", "std::vector", "en.cppreference.com", true, 0)
            ],
            elapsedDwellMs: 30_000);

        IReadOnlyList<ContextClusterSummary> clusters = store.ListContextClusters();
        Assert.Single(clusters);
        Assert.Equal("VS Code: ProjectRewind", clusters[0].Label);
        Assert.Equal(2, clusters[0].LinkedTabCount);

        ContextClusterDetail? detail = store.GetContextClusterDetail(clusters[0].Id);
        Assert.NotNull(detail);
        Assert.Equal(3, detail.Snapshots.Count);
        Assert.Equal(2, detail.UniqueTabs.Count);

        // 4) Switch to same project 15 minutes (> 10m) later -> starts a new cluster
        store.RecordSnapshotOrIncrementDwell(
            t0 + 240_000 + 900_000,
            "Code.exe",
            "main.cpp - ProjectRewind - Visual Studio Code",
            @"C:\VSCode\Code.exe",
            @"C:\work\ProjectRewind",
            idleDurationMs: 0,
            tabs: Array.Empty<RecallTabEntry>(),
            elapsedDwellMs: 10_000);

        Assert.Equal(2, store.ListContextClusters().Count);
    }

    [Fact]
    public void ContextClusters_ReverseAbsorbsRecentBrowserResearch_WhenDesktopAppOpensWithin90s()
    {
        Directory.CreateDirectory(_tempDir);
        string dbPath = Path.Combine(_tempDir, "reverse.db");
        var store = new SqliteRecallStore(dbPath);
        store.Initialize(seedDefaultPrivacyRules: false);

        long t0 = 1_765_482_000_000;
        store.RecordSnapshotOrIncrementDwell(
            t0,
            "chrome.exe",
            "Microsoft.Data.Sqlite docs",
            @"C:\Chrome\chrome.exe",
            null,
            0,
            [new RecallTabEntry(1, 0, "https://learn.microsoft.com/dotnet/standard/data/sqlite/", "https://learn.microsoft.com/dotnet/standard/data/sqlite", "SQLite docs", "learn.microsoft.com", true)],
            elapsedDwellMs: 15_000);

        store.RecordSnapshotOrIncrementDwell(
            t0 + 40_000,
            "Code.exe",
            "SqliteRecallStore.cs - ProjectRewind",
            @"C:\VSCode\Code.exe",
            @"C:\work\ProjectRewind",
            0,
            Array.Empty<RecallTabEntry>(),
            elapsedDwellMs: 20_000);

        IReadOnlyList<ContextClusterSummary> clusters = store.ListContextClusters();
        Assert.Single(clusters);
        Assert.Equal("VS Code: ProjectRewind", clusters[0].Label);
        Assert.Equal(1, clusters[0].LinkedTabCount);
    }

    [Fact]
    public void WorkspaceRestorePlan_DeduplicatesAppsAndTriggersPreRestoreThreshold()
    {
        var tabs9 = Enumerable.Range(0, 9)
            .Select(i => new RecallTabEntry(1, i, $"https://example.com/{i}", $"https://example.com/{i}", $"Page {i}", "example.com", i == 0, 5000))
            .ToList();

        var detail = new ContextClusterDetail(
            new ContextClusterSummary(1, "VS Code: Demo", "Code.exe", "app:code.exe|demo", "example.com", 1_765_481_400_000, 1_765_481_900_000, 500_000, 3, 9),
            [
                new RecallSnapshotRecord(1, 1_765_481_400_000, "Code.exe", "Demo", @"C:\VSCode\Code.exe", @"C:\Demo", 0, 1, null, 200_000, tabs9),
                new RecallSnapshotRecord(2, 1_765_481_500_000, "Code.exe", "Demo", @"C:\VSCode\Code.exe", @"C:\Demo", 0, 1, null, 150_000, Array.Empty<RecallTabEntry>()),
                new RecallSnapshotRecord(3, 1_765_481_600_000, "chrome.exe", "Example", @"C:\Chrome\chrome.exe", null, 0, 1, null, 150_000, tabs9)
            ],
            tabs9);

        WorkspaceRestorePlan plan = SessionRestorer.BuildWorkspaceRestorePlan(detail);
        Assert.Single(plan.DesktopApps); // Browsers filtered out & duplicate Code.exe merged
        Assert.Equal(9, plan.BrowserTabs.Count);
        Assert.True(SessionRestorer.ShouldPromptPreRestore(plan));

        WorkspaceRestorePlan smallPlan = plan with { BrowserTabs = tabs9.Take(4).ToList() };
        Assert.False(SessionRestorer.ShouldPromptPreRestore(smallPlan));

        WorkspaceRestorePlan multiAppPlan = smallPlan with
        {
            DesktopApps =
            [
                plan.DesktopApps[0],
                new WorkspaceDesktopTarget("notepad.exe", @"C:\Windows\notepad.exe", "notes.txt", null),
                new WorkspaceDesktopTarget("WindowsTerminal.exe", @"C:\WT\wt.exe", "PowerShell", null)
            ]
        };
        Assert.True(SessionRestorer.ShouldPromptPreRestore(multiAppPlan));
    }

    [Fact]
    public void V2RestoreWorkspaceAndPrivacyRulesSerialization_AndExtensionManifestAssetsExist()
    {
        var win = new CapturedBrowserWindow(
            0,
            0,
            1280,
            800,
            "normal",
            [new CapturedBrowserTab(0, "https://github.com", true, false, 0, 100, "GitHub")]);

        byte[] restoreBytes = BrowserBridgeServer.SerializeV2RestoreWorkspace("wsp-1", [win], "Dec 12 01:15", useTabGroup: true);
        using (JsonDocument doc = JsonDocument.Parse(restoreBytes))
        {
            Assert.Equal("2.0", doc.RootElement.GetProperty("version").GetString());
            Assert.Equal("RESTORE_WORKSPACE", doc.RootElement.GetProperty("type").GetString());
            Assert.Equal("wsp-1", doc.RootElement.GetProperty("reqId").GetString());
            Assert.True(doc.RootElement.GetProperty("payload").GetProperty("useTabGroup").GetBoolean());
            Assert.Equal("Dec 12 01:15", doc.RootElement.GetProperty("payload").GetProperty("timestampLabel").GetString());
        }

        byte[] rulesBytes = BrowserBridgeServer.SerializeV2PrivacyRulesSync(
        [
            new PrivacyRule(1, PrivacyRuleTypes.AppExe, "KeePass.exe", true),
            new PrivacyRule(2, PrivacyRuleTypes.DomainRegex, @"/login", true)
        ]);
        using (JsonDocument rdoc = JsonDocument.Parse(rulesBytes))
        {
            Assert.Equal("PRIVACY_RULES_SYNC", rdoc.RootElement.GetProperty("type").GetString());
            JsonElement rulesArray = rdoc.RootElement.GetProperty("payload").GetProperty("rules");
            Assert.Equal(1, rulesArray.GetArrayLength()); // APP_EXE kept desktop-only
            Assert.Equal("/login", rulesArray[0].GetProperty("pattern").GetString());
        }

        string extRoot = FindRepoDirectory("ProjectRewind.Extension");
        Assert.True(File.Exists(Path.Combine(extRoot, "popup.html")));
        Assert.True(File.Exists(Path.Combine(extRoot, "popup.js")));
        Assert.True(File.Exists(Path.Combine(extRoot, "options.html")));
        Assert.True(File.Exists(Path.Combine(extRoot, "options.js")));
        Assert.True(File.Exists(Path.Combine(extRoot, "icons", "icon16.png")));
        Assert.True(File.Exists(Path.Combine(extRoot, "icons", "icon48.png")));
        Assert.True(File.Exists(Path.Combine(extRoot, "icons", "icon128.png")));

        using JsonDocument manifest = JsonDocument.Parse(File.ReadAllText(Path.Combine(extRoot, "manifest.json")));
        string[] perms = manifest.RootElement.GetProperty("permissions").EnumerateArray().Select(x => x.GetString()!).ToArray();
        Assert.Contains("storage", perms);
        Assert.Contains("tabGroups", perms);
        Assert.Equal("popup.html", manifest.RootElement.GetProperty("action").GetProperty("default_popup").GetString());
        Assert.Equal("options.html", manifest.RootElement.GetProperty("options_page").GetString());
    }

    private static string FindRepoDirectory(string folderName)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            string candidate = Path.Combine(dir.FullName, folderName);
            if (Directory.Exists(candidate))
            {
                return candidate;
            }

            dir = dir.Parent;
        }

        throw new DirectoryNotFoundException($"Could not locate {folderName}");
    }
}
