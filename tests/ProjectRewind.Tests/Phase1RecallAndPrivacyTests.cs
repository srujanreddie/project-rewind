using System.Text.Json;
using Microsoft.Data.Sqlite;
using ProjectRewind.App;
using Xunit;

namespace ProjectRewind.Tests;

public sealed class Phase1RecallAndPrivacyTests : IDisposable
{
    private readonly string _tempDir = Path.Combine(
        Path.GetTempPath(),
        "ProjectRewindPhase1Tests",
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
                // Best-effort cleanup of temp sqlite files.
            }
        }
    }

    [Fact]
    public void SqliteRecallStore_InitializesWalFts5Idempotently_AndSyncsFtsTriggersOnDeleteCascade()
    {
        Directory.CreateDirectory(_tempDir);
        string dbPath = Path.Combine(_tempDir, "rewind.db");
        var store = new SqliteRecallStore(dbPath);

        store.Initialize();
        store.Initialize(); // Must remain idempotent without wiping seeded rules

        IReadOnlyList<PrivacyRule> seededRules = store.ListPrivacyRules();
        Assert.True(seededRules.Count >= 6);

        var tabs = new[]
        {
            new RecallTabEntry(
                WindowId: 1,
                TabIndex: 0,
                Url: "https://github.com/dotnet/runtime?utm_source=x",
                NormalizedUrl: "https://github.com/dotnet/runtime",
                Title: "dotnet runtime repository",
                Domain: "github.com",
                IsActive: true)
        };

        long snapshotId = store.RecordSnapshotOrIncrementDwell(
            DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
            "Code.exe",
            "Program.cs - ProjectRewind",
            @"C:\Program Files\VS Code\Code.exe",
            @"C:\work\ProjectRewind",
            idleDurationMs: 0,
            tabs,
            elapsedDwellMs: 3200);

        Assert.True(snapshotId > 0);
        Assert.Equal(1, store.GetSnapshotCount());

        using var conn = new SqliteConnection($"Data Source={dbPath};Pooling=false");
        conn.Open();

        using (SqliteCommand modeCmd = conn.CreateCommand())
        {
            modeCmd.CommandText = "PRAGMA journal_mode;";
            Assert.Equal("wal", Convert.ToString(modeCmd.ExecuteScalar())?.ToLowerInvariant());
        }

        // Insert a pinned moment and verify FTS5 matches snapshot, browser_tab, and pinned_moment
        using (SqliteCommand pinCmd = conn.CreateCommand())
        {
            pinCmd.CommandText = """
                INSERT INTO pinned_moments (snapshot_id, created_utc, note, tags)
                VALUES ($sid, $ts, 'Fixed sqlite linker bug', '#sqlite,#bugfix');
                """;
            pinCmd.Parameters.AddWithValue("$sid", snapshotId);
            pinCmd.Parameters.AddWithValue("$ts", DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
            pinCmd.ExecuteNonQuery();
        }

        Assert.Equal(1, CountFtsMatches(conn, "ProjectRewind"));
        Assert.Equal(1, CountFtsMatches(conn, "github"));
        Assert.Equal(1, CountFtsMatches(conn, "linker"));

        // Delete snapshot -> triggers cascade delete to browser_tabs & pinned_moments -> FTS5 must stay synced
        using (SqliteCommand delCmd = conn.CreateCommand())
        {
            delCmd.CommandText = "PRAGMA foreign_keys=ON; DELETE FROM snapshots WHERE id = $id;";
            delCmd.Parameters.AddWithValue("$id", snapshotId);
            delCmd.ExecuteNonQuery();
        }

        Assert.Equal(0, store.GetSnapshotCount());
        Assert.Equal(0, CountFtsMatches(conn, "ProjectRewind"));
        Assert.Equal(0, CountFtsMatches(conn, "github"));
        Assert.Equal(0, CountFtsMatches(conn, "linker"));
    }

    [Fact]
    public void SqliteRecallStore_MergesConsecutiveDuplicateSnapshots_AndBreaksOnChangeOrIdle()
    {
        Directory.CreateDirectory(_tempDir);
        string dbPath = Path.Combine(_tempDir, "dedup.db");
        var store = new SqliteRecallStore(dbPath);
        store.Initialize(seedDefaultPrivacyRules: false);

        var tabs = new[]
        {
            new RecallTabEntry(1, 0, "https://docs.python.org/3/?utm_medium=social", "https://docs.python.org/3", "Python Docs", "docs.python.org", true)
        };

        long t0 = 1_765_481_400_000;
        long id1 = store.RecordSnapshotOrIncrementDwell(t0, "chrome.exe", "Python Docs", null, null, 0, tabs, 3000);
        long id2 = store.RecordSnapshotOrIncrementDwell(t0 + 5000, "chrome.exe", "Python Docs", null, null, 0, tabs, 5000);

        Assert.Equal(id1, id2);
        Assert.Equal(1, store.GetSnapshotCount());

        using var conn = new SqliteConnection($"Data Source={dbPath};Pooling=false");
        conn.Open();
        using (SqliteCommand cmd = conn.CreateCommand())
        {
            cmd.CommandText = "SELECT dwell_ms FROM browser_tabs WHERE snapshot_id = $id;";
            cmd.Parameters.AddWithValue("$id", id1);
            Assert.Equal(8000L, Convert.ToInt64(cmd.ExecuteScalar()));
        }

        // Breaking chain after idle creates a fresh snapshot row even for identical state
        store.MarkDeduplicationBreak();
        long id3 = store.RecordSnapshotOrIncrementDwell(t0 + 300_000, "chrome.exe", "Python Docs", null, null, 180_000, tabs, 3000);
        Assert.NotEqual(id1, id3);
        Assert.Equal(2, store.GetSnapshotCount());
    }

    [Fact]
    public void UrlNormalizer_StripsTrackingParamsTrailingSlashesAndDetectsNoiseUrls()
    {
        (string norm1, string dom1) = UrlNormalizer.Normalize("https://GitHub.com/owner/repo/?utm_source=twitter&utm_campaign=launch&tab=readme&fbclid=123#section");
        (string norm2, string dom2) = UrlNormalizer.Normalize("https://github.com/owner/repo?tab=readme&gclid=abc&ref=hn");

        Assert.Equal("github.com", dom1);
        Assert.Equal("github.com", dom2);
        Assert.Equal("https://github.com/owner/repo?tab=readme", norm1);
        Assert.Equal(norm1, norm2);

        Assert.True(UrlNormalizer.IsNoiseUrl("chrome://newtab/"));
        Assert.True(UrlNormalizer.IsNoiseUrl("edge://newtab"));
        Assert.True(UrlNormalizer.IsNoiseUrl("about:blank"));
        Assert.True(UrlNormalizer.IsNoiseUrl("chrome-extension://abcdef/popup.html"));
        Assert.False(UrlNormalizer.IsNoiseUrl("https://cppreference.com/w/cpp"));
        Assert.True(WindowCapture.IsNoiseRecallTitle("Task Switching"));
        Assert.True(WindowCapture.IsNoiseRecallTitle("  "));
        Assert.False(WindowCapture.IsNoiseRecallTitle("main.cpp - Visual Studio Code"));
    }

    [Fact]
    public void PrivacyEngine_BlocksAppsDomainsAndIncognito_AndManualPauseOverridesAutoResume()
    {
        Directory.CreateDirectory(_tempDir);
        string dbPath = Path.Combine(_tempDir, "privacy.db");
        var store = new SqliteRecallStore(dbPath);
        store.Initialize();

        var engine = new PrivacyEngine();
        engine.LoadRules(store.ListPrivacyRules());

        Assert.True(engine.IsWindowBlocked("Bitwarden.exe", @"C:\Program Files\Bitwarden\Bitwarden.exe", "Bitwarden", out _));
        Assert.True(engine.IsWindowBlocked("chrome.exe", null, "PayPal Checkout - InPrivate", out _));
        Assert.False(engine.IsWindowBlocked("Code.exe", @"C:\VSCode\Code.exe", "Program.cs - ProjectRewind", out _));

        // Active tab hits accounts.google.com privacy rule + background tab is normal docs
        var session = new CapturedBrowserSession(
            "chrome",
            [
                new CapturedBrowserWindow(0, 0, 1280, 800, "normal",
                [
                    new CapturedBrowserTab(0, "https://accounts.google.com/v3/signin", Active: true, Pinned: false, 0, 0, "Sign in - Google Accounts"),
                    new CapturedBrowserTab(1, "https://stripe.com/dashboard", Active: false, Pinned: false, 0, 0, "Stripe"),
                    new CapturedBrowserTab(2, "chrome://newtab/", Active: false, Pinned: false, 0, 0, "New Tab"),
                    new CapturedBrowserTab(3, "https://learn.microsoft.com/dotnet/", Active: false, Pinned: false, 0, 0, ".NET Docs")
                ])
            ]);

        (IReadOnlyList<RecallTabEntry> allowed, bool activeBlocked, string? reason) = engine.FilterBrowserTabs([session]);
        Assert.True(activeBlocked);
        Assert.NotNull(reason);
        Assert.Single(allowed);
        Assert.Equal("learn.microsoft.com", allowed[0].Domain);

        // CRUD add/disable/delete
        PrivacyRule custom = store.AddOrEnablePrivacyRule(PrivacyRuleTypes.DomainRegex, @"internal\.corp\.local");
        engine.LoadRules(store.ListPrivacyRules());
        Assert.True(engine.IsTabBlocked("https://wiki.internal.corp.local/hr", "wiki.internal.corp.local", "HR", out _));

        store.SetPrivacyRuleEnabled(custom.Id, false);
        engine.LoadRules(store.ListPrivacyRules());
        Assert.False(engine.IsTabBlocked("https://wiki.internal.corp.local/hr", "wiki.internal.corp.local", "HR", out _));

        Assert.True(store.DeletePrivacyRule(custom.Id));

        // Precedence: Manual pause must override screen unlock / rule clear until explicitly unpaused or expired
        DateTimeOffset now = new(2026, 12, 12, 10, 0, 0, TimeSpan.Zero);
        engine.UpdateEnvironmentSignals(isScreenLocked: true, nowUtc: now);
        Assert.Equal(RecordingState.AutoPaused, engine.GetStatus(now).State);

        engine.SetManualPause(true, duration: TimeSpan.FromMinutes(15), nowUtc: now);
        Assert.Equal(RecordingState.ManuallyPaused, engine.GetStatus(now).State);

        engine.UpdateEnvironmentSignals(isScreenLocked: false, isIdle: false, privacyPauseReason: null, updatePrivacyReason: true, nowUtc: now.AddMinutes(5));
        Assert.Equal(RecordingState.ManuallyPaused, engine.GetStatus(now.AddMinutes(5)).State);

        // Timed pause expires cleanly after 15 minutes
        Assert.Equal(RecordingState.Active, engine.GetStatus(now.AddMinutes(16)).State);
    }

    [Fact]
    public void DwellDebouncer_FiltersFlickersUnderThreshold_AndAccumulatesAfterDwell()
    {
        var debouncer = new DwellDebouncer();

        // Rapid switching < 3000 ms yields 0 commits
        debouncer.ObserveEvent("WindowA", 0, out _);
        Assert.False(debouncer.TryGetCommitDeltaMs(1500, 3000, out _, out _));

        debouncer.ObserveEvent("WindowB", 1800, out bool switched);
        Assert.True(switched);
        Assert.False(debouncer.TryGetCommitDeltaMs(3500, 3000, out _, out _));

        // Staying on WindowB past 3000ms commits initial dwell, then incremental deltas
        Assert.True(debouncer.TryGetCommitDeltaMs(4900, 3000, out string? key, out long firstDelta));
        Assert.Equal("WindowB", key);
        Assert.Equal(3100, firstDelta);

        Assert.True(debouncer.TryGetCommitDeltaMs(9900, 3000, out string? key2, out long nextDelta));
        Assert.Equal("WindowB", key2);
        Assert.Equal(5000, nextDelta);
    }

    [Fact]
    public void HotkeyParser_AndV2PauseEnvelope_MatchSpecification()
    {
        Assert.True(TrayAppContext.TryParseHotkey("Ctrl+Shift+P", out uint mods, out uint vk));
        Assert.Equal(NativeMethods.ModControl | NativeMethods.ModShift | NativeMethods.ModNoRepeat, mods);
        Assert.Equal((uint)'P', vk);
        Assert.False(TrayAppContext.TryParseHotkey("Ctrl+InvalidKeyName123", out _, out _));

        byte[] jsonBytes = BrowserBridgeServer.SerializeV2PauseState(
            new RecordingStatusInfo(RecordingState.AutoPaused, "Privacy Rule"));
        using JsonDocument doc = JsonDocument.Parse(jsonBytes);
        Assert.Equal("2.0", doc.RootElement.GetProperty("version").GetString());
        Assert.Equal("PAUSE_STATE", doc.RootElement.GetProperty("type").GetString());
        Assert.Equal("AUTO_PAUSED", doc.RootElement.GetProperty("payload").GetProperty("status").GetString());
        Assert.Equal("Privacy Rule", doc.RootElement.GetProperty("payload").GetProperty("reason").GetString());
    }

    private static long CountFtsMatches(SqliteConnection conn, string query)
    {
        using SqliteCommand cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT COUNT(*) FROM recall_fts WHERE recall_fts MATCH $q;";
        cmd.Parameters.AddWithValue("$q", query);
        return Convert.ToInt64(cmd.ExecuteScalar());
    }
}
