using Microsoft.Data.Sqlite;
using ProjectRewind.App;
using Xunit;

namespace ProjectRewind.Tests;

public sealed class Phase5ClipboardTimeCapsuleTests : IDisposable
{
    private readonly string _tempDir = Path.Combine(
        Path.GetTempPath(),
        "ProjectRewindPhase5Tests",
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

    [Theory]
    [InlineData("ghp_1234567890abcdefghij1234567890abcdef")]
    [InlineData("sk-proj-abcdefghijklmnopqrstuvwxyz123456")]
    [InlineData("AIzaSyDummyKeyForUnitTesting1234567890")]
    [InlineData("AKIAIOSFODNN7EXAMPLE")]
    [InlineData("eyJhbGciOiJIUzI1NiIsInR5cCI6IkpXVCJ9.eyJzdWIiOiIxMjM0NTY3ODkwIn0.dozjgNryP4J3jVmNHl0w5N_XgL0n3I9PlFUP0THsR8U")]
    [InlineData("-----BEGIN RSA PRIVATE KEY-----\nMIIEowIBAAKCAQEA...\n-----END RSA PRIVATE KEY-----")]
    [InlineData("4111-1111-1111-1111")]
    [InlineData("4242 4242 4242 4242")]
    public void FilterClipboardText_DropsStandaloneSecretsAndLuhnCards(string secret)
    {
        var privacy = new PrivacyEngine();

        ClipboardFilterResult result = privacy.FilterClipboardText(secret);

        Assert.False(result.ShouldStore);
        Assert.Equal(string.Empty, result.Content);
    }

    [Fact]
    public void FilterClipboardText_RedactsInlineSecretsWhileKeepingUsefulErrorsAndCommands()
    {
        var privacy = new PrivacyEngine();

        ClipboardFilterResult cmd = privacy.FilterClipboardText(
            "curl -H \"Authorization: Bearer secretToken123456\" https://api.example.com/status");
        Assert.True(cmd.ShouldStore);
        Assert.Equal("Command", cmd.Kind);
        Assert.True(cmd.RedactedCount >= 1);
        Assert.DoesNotContain("secretToken123456", cmd.Content);
        Assert.Contains("[REDACTED]", cmd.Content);

        ClipboardFilterResult err = privacy.FilterClipboardText(
            "SQLite Error 19: failed for Server=localhost;Password=TopSecretPass99;Token expired");
        Assert.True(err.ShouldStore);
        Assert.Equal("Error", err.Kind);
        Assert.True(err.RedactedCount >= 1);
        Assert.DoesNotContain("TopSecretPass99", err.Content);
        Assert.Contains("SQLite Error 19", err.Content);
        Assert.Contains("Token expired", err.Content);

        // Non-Luhn 13-digit epoch timestamp inside text must not be mangled
        ClipboardFilterResult ts = privacy.FilterClipboardText("Snapshot ts=1765481400000 ok");
        Assert.True(ts.ShouldStore);
        Assert.Equal(0, ts.RedactedCount);
        Assert.Contains("1765481400000", ts.Content);
    }

    [Fact]
    public void FilterClipboardText_BlocksSensitiveUrlsAndNormalizesTrackingParams()
    {
        var store = new SqliteRecallStore(Path.Combine(_tempDir, "rules.db"));
        store.Initialize();

        var privacy = new PrivacyEngine();
        privacy.LoadRules(store.ListPrivacyRules());

        Assert.True(privacy.IsWindowBlocked("Bitwarden.exe", @"C:\Apps\Bitwarden.exe", "Bitwarden", out _));
        Assert.True(privacy.IsWindowBlocked("1Password.exe", @"C:\Apps\1Password.exe", "1Password", out _));
        Assert.True(privacy.IsWindowBlocked("KeePassXC.exe", @"C:\Apps\KeePassXC.exe", "KeePassXC", out _));
        Assert.True(privacy.IsWindowBlocked("chrome.exe", @"C:\Chrome\chrome.exe", "Secret - InPrivate", out _));

        ClipboardFilterResult bankUrl = privacy.FilterClipboardText("https://www.chase.com/web/auth/dashboard");
        Assert.False(bankUrl.ShouldStore);

        ClipboardFilterResult docsUrl = privacy.FilterClipboardText("https://learn.microsoft.com/dotnet/api?utm_source=copilot&view=net-10.0");
        Assert.True(docsUrl.ShouldStore);
        Assert.Equal("Url", docsUrl.Kind);
        Assert.DoesNotContain("utm_source", docsUrl.Content);
        Assert.Contains("view=net-10.0", docsUrl.Content);
    }

    [Fact]
    public void SqliteRecallStore_LinksClipboardSnippetsAndSupportsClipSearchPrefix()
    {
        Directory.CreateDirectory(_tempDir);
        string dbPath = Path.Combine(_tempDir, "clip_recall.db");
        var store = new SqliteRecallStore(dbPath);
        store.Initialize();

        long baseTs = new DateTimeOffset(2026, 12, 12, 9, 30, 0, TimeSpan.Zero).ToUnixTimeMilliseconds();

        long id1 = store.RecordClipboardSnippet(
            baseTs,
            "Error",
            "WindowsTerminal.exe",
            "Developer PowerShell - PROJECT REWIND",
            @"C:\Windows\System32\WindowsTerminal.exe",
            @"C:\Repo",
            "Microsoft.Data.Sqlite.SqliteException: SQLite Error 19: UNIQUE constraint failed",
            redactedCount: 0);
        Assert.True(id1 > 0);

        // Identical back-to-back copy within 5 minutes is deduplicated
        long dupId = store.RecordClipboardSnippet(
            baseTs + 10_000,
            "Error",
            "WindowsTerminal.exe",
            "Developer PowerShell - PROJECT REWIND",
            @"C:\Windows\System32\WindowsTerminal.exe",
            @"C:\Repo",
            "Microsoft.Data.Sqlite.SqliteException: SQLite Error 19: UNIQUE constraint failed",
            redactedCount: 0);
        Assert.Equal(0, dupId);

        long id2 = store.RecordClipboardSnippet(
            baseTs + 60_000,
            "Command",
            "Code.exe",
            "MainForm.cs - PROJECT REWIND",
            @"C:\VSCode\Code.exe",
            @"C:\Repo",
            "dotnet test tests/ProjectRewind.Tests/ProjectRewind.Tests.csproj -c Release",
            redactedCount: 0);
        Assert.True(id2 > id1);

        // Verify FTS clip: query finds the SQLite error snippet
        IReadOnlyList<RecallSearchHit> errHits = SearchQueryEngine.Search(store, "clip:sqlite error");
        Assert.NotEmpty(errHits);
        Assert.Contains("[Error]", errHits[0].Snippet);
        Assert.Contains("SQLite Error 19", errHits[0].Snippet);

        // Verify standalone clip: lists snippets without keyword
        IReadOnlyList<RecallSearchHit> allClips = SearchQueryEngine.Search(store, "clip:");
        Assert.Equal(2, allClips.Count);

        // Verify fuzzy typo fallback for clip:sqlte
        IReadOnlyList<RecallSearchHit> fuzzyHits = SearchQueryEngine.Search(store, "clip:sqlte");
        Assert.NotEmpty(fuzzyHits);

        // Verify SnapshotDetail loads ClipboardSnippets and TimelineBucket tracks ClipboardCount
        RecallSnapshotRecord? detail = store.GetSnapshotDetail(errHits[0].SnapshotId);
        Assert.NotNull(detail);
        Assert.NotNull(detail!.ClipboardSnippets);
        Assert.Contains(detail.ClipboardSnippets!, c => c.Content.Contains("SQLite Error 19"));

        TimelineDayBucket bucket = store.GetTimelineDayBucket(new DateOnly(2026, 12, 12), TimeZoneInfo.Utc);
        Assert.Contains(bucket.Snapshots, s => s.ClipboardCount > 0);
    }
}
