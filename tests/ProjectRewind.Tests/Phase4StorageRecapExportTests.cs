using System.Text.Json;
using Microsoft.Data.Sqlite;
using ProjectRewind.App;
using SkiaSharp;
using Xunit;

namespace ProjectRewind.Tests;

public sealed class Phase4StorageRecapExportTests : IDisposable
{
    private readonly string _tempDir = Path.Combine(
        Path.GetTempPath(),
        "ProjectRewindPhase4Tests",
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
    public void SqliteRecallStore_UpgradesExistingVersion2DatabaseToVersion3WithoutUniqueConstraintError()
    {
        Directory.CreateDirectory(_tempDir);
        string dbPath = Path.Combine(_tempDir, "upgrade_v2_to_v3.db");

        // Simulate a Phase 2 / Phase 3 rewind.db stopped at schema_migrations version 2
        using (var conn = new SqliteConnection($"Data Source={dbPath};Pooling=false"))
        {
            conn.Open();
            using SqliteCommand setup = conn.CreateCommand();
            setup.CommandText = """
                CREATE TABLE schema_migrations (version INTEGER PRIMARY KEY, applied_utc INTEGER NOT NULL, description TEXT NOT NULL);
                CREATE TABLE context_clusters (id INTEGER PRIMARY KEY AUTOINCREMENT, label TEXT NOT NULL, primary_app TEXT NOT NULL, started_utc INTEGER NOT NULL, ended_utc INTEGER NOT NULL, cluster_key TEXT, dominant_domain TEXT, snapshot_count INTEGER DEFAULT 1);
                CREATE TABLE snapshots (id INTEGER PRIMARY KEY AUTOINCREMENT, timestamp_utc INTEGER NOT NULL, active_app_name TEXT NOT NULL, active_window_title TEXT NOT NULL, active_exe_path TEXT, active_doc_path TEXT, idle_duration_ms INTEGER DEFAULT 0, context_cluster_id INTEGER REFERENCES context_clusters(id) ON DELETE SET NULL, thumbnail_path TEXT, dwell_ms INTEGER DEFAULT 0, signature TEXT);
                CREATE TABLE browser_tabs (id INTEGER PRIMARY KEY AUTOINCREMENT, snapshot_id INTEGER NOT NULL REFERENCES snapshots(id) ON DELETE CASCADE, window_id INTEGER NOT NULL, tab_index INTEGER NOT NULL, url TEXT NOT NULL, normalized_url TEXT NOT NULL, title TEXT NOT NULL, domain TEXT NOT NULL, is_active INTEGER DEFAULT 0, dwell_ms INTEGER DEFAULT 0);
                CREATE TABLE pinned_moments (id INTEGER PRIMARY KEY AUTOINCREMENT, snapshot_id INTEGER NOT NULL REFERENCES snapshots(id) ON DELETE CASCADE, created_utc INTEGER NOT NULL, note TEXT NOT NULL, tags TEXT);
                CREATE TABLE privacy_rules (id INTEGER PRIMARY KEY AUTOINCREMENT, rule_type TEXT NOT NULL, pattern TEXT NOT NULL UNIQUE, is_enabled INTEGER DEFAULT 1);
                INSERT INTO schema_migrations (version, applied_utc, description) VALUES (1, 1000, 'v1');
                INSERT INTO schema_migrations (version, applied_utc, description) VALUES (2, 2000, 'v2');
                """;
            setup.ExecuteNonQuery();
        }

        var store = new SqliteRecallStore(dbPath);
        store.Initialize(seedDefaultPrivacyRules: true);
        store.Initialize(seedDefaultPrivacyRules: true);

        using var verifyConn = new SqliteConnection($"Data Source={dbPath};Pooling=false");
        verifyConn.Open();
        using SqliteCommand maxVer = verifyConn.CreateCommand();
        maxVer.CommandText = "SELECT MAX(version) FROM schema_migrations;";
        Assert.Equal(3L, Convert.ToInt64(maxVer.ExecuteScalar()));
    }

    [Fact]
    public void StorageMaintenance_PrunesExpiredRespectsPinned_AndEnforces90PercentCap()
    {
        Directory.CreateDirectory(_tempDir);
        string dbPath = Path.Combine(_tempDir, "storage.db");
        var store = new SqliteRecallStore(dbPath);
        store.Initialize(seedDefaultPrivacyRules: false);
        store.Initialize(seedDefaultPrivacyRules: false); // Verify v3 migration idempotency

        var now = new DateTimeOffset(2026, 12, 12, 12, 0, 0, TimeSpan.Zero);
        long oldExpiredMs = now.AddDays(-45).ToUnixTimeMilliseconds();
        long recentBaseMs = now.AddDays(-2).ToUnixTimeMilliseconds();

        // 1) Old expired unpinned snapshot -> should be deleted
        store.RecordSnapshotOrIncrementDwell(oldExpiredMs, "notepad.exe", "OldScratch.txt", null, null, 0, Array.Empty<RecallTabEntry>(), 5000, true);

        // 2) Old expired pinned snapshot + dummy thumbnail -> MUST be preserved when prunePinned=false
        long pinnedSnapId = store.RecordSnapshotOrIncrementDwell(oldExpiredMs + 10_000, "Code.exe", "KeepMe.cs", null, null, 0, Array.Empty<RecallTabEntry>(), 15_000, true);
        store.AddPinnedMoment(pinnedSnapId, oldExpiredMs + 10_000, "Important design checkpoint", "#design");

        // 3) 10 recent unpinned snapshots
        for (int i = 0; i < 10; i++)
        {
            store.RecordSnapshotOrIncrementDwell(recentBaseMs + i * 20_000L, "chrome.exe", $"Recent Page {i}", null, null, 0, Array.Empty<RecallTabEntry>(), 8000, true);
        }

        Assert.Equal(12, store.GetSnapshotCount());

        // Simulated size = 100 bytes per snapshot; cap = 500 bytes -> 90% target = 450 bytes -> <= 4 snapshots may remain
        StorageMaintenanceReport report = store.PruneExpiredAndOverCap(
            retentionDays: 30,
            maxStorageCapBytes: 500,
            prunePinned: false,
            dataFolderPath: _tempDir,
            nowUtcOverride: now,
            computeFolderBytesOverride: _ => store.GetSnapshotCount() * 100L);

        Assert.Equal(1, report.ExpiredSnapshotsDeleted);
        Assert.True(report.CapTrimmedSnapshotsDeleted >= 7);
        Assert.True(report.FolderBytesAfter < 450); // Strictly < 90% of 500-byte cap
        Assert.NotEmpty(store.ListPinnedMoments()); // Pinned moment still intact!
    }

    [Fact]
    public async Task CompressionPipeline_RoundTripsZstdPayloads_AndDeduplicatesWebpThumbnailsViaSsim()
    {
        Directory.CreateDirectory(_tempDir);
        string dbPath = Path.Combine(_tempDir, "compress.db");
        var store = new SqliteRecallStore(dbPath);
        store.Initialize(seedDefaultPrivacyRules: false);

        long snapId = store.RecordSnapshotOrIncrementDwell(
            DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
            "Code.exe",
            "CompressionTest.cs",
            null,
            null,
            0,
            Array.Empty<RecallTabEntry>(),
            4000,
            true);

        string bigText = string.Join("\n", Enumerable.Repeat("ProjectRewind privacy-first local recall payload text.", 40));
        byte[] compressed = StorageMaintenanceService.CompressTextZstd(bigText);
        Assert.True(compressed.Length < bigText.Length);

        store.SaveArchivedZstdPayload(snapId, bigText.Length, compressed);
        byte[]? loadedBlob = store.TryReadArchivedZstdPayload(snapId);
        Assert.NotNull(loadedBlob);
        Assert.Equal(bigText, StorageMaintenanceService.DecompressTextZstd(loadedBlob!));

        // WebP 1280px max width + SSIM > 0.97 deduplication
        using var frame1 = new SKBitmap(1920, 1080);
        frame1.Erase(new SKColor(25, 45, 95, 255));
        using var frameIdentical = frame1.Copy();
        using var frameDistinct = new SKBitmap(1920, 1080);
        frameDistinct.Erase(new SKColor(220, 210, 40, 255));

        string webp1 = Path.Combine(_tempDir, "thumbnails", "frame1.webp");
        string webpDup = Path.Combine(_tempDir, "thumbnails", "frame_dup.webp");
        string webp2 = Path.Combine(_tempDir, "thumbnails", "frame2.webp");

        Assert.True(await StorageMaintenanceService.SaveWebpThumbnailIfDistinctAsync(frame1, webp1, previousFrame: null, quality: 70, maxWidth: 1280));
        Assert.True(File.Exists(webp1));
        using (SKBitmap? savedInfo = SKBitmap.Decode(webp1))
        {
            Assert.NotNull(savedInfo);
            Assert.Equal(1280, savedInfo!.Width);
            Assert.Equal(720, savedInfo.Height);
        }

        // Identical visual frame -> SSIM > 0.97 -> skipped!
        Assert.False(await StorageMaintenanceService.SaveWebpThumbnailIfDistinctAsync(frameIdentical, webpDup, previousFrame: frame1, quality: 70, maxWidth: 1280));
        Assert.False(File.Exists(webpDup));

        // Distinct frame -> saved!
        Assert.True(await StorageMaintenanceService.SaveWebpThumbnailIfDistinctAsync(frameDistinct, webp2, previousFrame: frame1, quality: 70, maxWidth: 1280));
        Assert.True(File.Exists(webp2));
    }

    [Fact]
    public void DailyRecapAndExporter_AggregateMetrics_AndProduceValidMarkdownAndJsonV2()
    {
        Directory.CreateDirectory(_tempDir);
        string dbPath = Path.Combine(_tempDir, "recap_export.db");
        var store = new SqliteRecallStore(dbPath);
        store.Initialize(seedDefaultPrivacyRules: false);

        DateOnly day = new(2026, 12, 11);
        TimeZoneInfo tz = TimeZoneInfo.Utc;
        long baseMs = new DateTimeOffset(2026, 12, 11, 10, 0, 0, TimeSpan.Zero).ToUnixTimeMilliseconds();

        long s1 = store.RecordSnapshotOrIncrementDwell(
            baseMs,
            "Code.exe",
            "Program.cs - ProjectRewind - Visual Studio Code",
            @"C:\VSCode\Code.exe",
            @"C:\work\ProjectRewind",
            0,
            Array.Empty<RecallTabEntry>(),
            120_000,
            true);
        store.AddPinnedMoment(s1, baseMs, "Completed SQLite WAL setup", "#sqlite,#arch");

        store.RecordSnapshotOrIncrementDwell(
            baseMs + 30_000,
            "chrome.exe",
            "FTS5 Documentation - SQLite",
            @"C:\Chrome\chrome.exe",
            null,
            0,
            [
                new RecallTabEntry(1, 0, "https://www.sqlite.org/fts5.html?utm_source=test", "https://www.sqlite.org/fts5.html", "SQLite FTS5 Extension", "www.sqlite.org", true, 90_000),
                new RecallTabEntry(1, 1, "https://github.com/dotnet/runtime", "https://github.com/dotnet/runtime", "dotnet/runtime", "github.com", false, 30_000)
            ],
            90_000,
            true);

        DailyRecapReport recap = DailyRecapService.BuildAndCacheRecap(store, day, tz);
        Assert.Equal(210_000, recap.TotalActiveMs);
        Assert.Equal("Code.exe", recap.TopApps[0].Name);
        Assert.Equal("www.sqlite.org", recap.TopDomains[0].Name);
        Assert.Single(recap.Clusters);
        Assert.Single(recap.PinnedMoments);

        DailyRecapReport? cached = DailyRecapService.TryLoadCachedRecap(store, day);
        Assert.NotNull(cached);
        Assert.Equal(recap.TotalActiveMs, cached!.TotalActiveMs);

        // Export Markdown
        var mdOpts = new ExportOptions(ExportScopeKind.DateRange, ExportFormatKind.Markdown, day, day, IncludeRawUrls: true, IncludeDwellTimes: true, IncludeDesktopApps: true);
        string md = ExportService.GenerateExportContent(store, mdOpts, tz);
        Assert.Contains("# ProjectRewind Workflow Export", md);
        Assert.Contains("[SQLite FTS5 Extension](https://www.sqlite.org/fts5.html)", md);
        Assert.Contains("> **[2026-12-11 10:00] Code.exe** — Completed SQLite WAL setup", md);

        // Privacy-redacted Markdown (IncludeRawUrls = false, IncludeDesktopApps = false)
        string redactedMd = ExportService.GenerateExportContent(
            store,
            mdOpts with { IncludeRawUrls = false, IncludeDesktopApps = false },
            tz);
        Assert.DoesNotContain("https://www.sqlite.org/fts5.html", redactedMd);

        // Lossless JSON v2.0 Export
        string json = ExportService.GenerateExportContent(store, mdOpts with { Format = ExportFormatKind.Json }, tz);
        using JsonDocument doc = JsonDocument.Parse(json);
        Assert.Equal("2.0", doc.RootElement.GetProperty("schema_version").GetString());
        Assert.Equal(2, doc.RootElement.GetProperty("snapshots").GetArrayLength());
        Assert.Single(doc.RootElement.GetProperty("pinned_moments").EnumerateArray());
        Assert.Single(doc.RootElement.GetProperty("context_clusters").EnumerateArray());
    }
}
