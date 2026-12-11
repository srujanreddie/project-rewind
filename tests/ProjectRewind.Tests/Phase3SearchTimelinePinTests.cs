using System.Diagnostics;
using Microsoft.Data.Sqlite;
using ProjectRewind.App;
using Xunit;

namespace ProjectRewind.Tests;

public sealed class Phase3SearchTimelinePinTests : IDisposable
{
    private readonly string _tempDir = Path.Combine(
        Path.GetTempPath(),
        "ProjectRewindPhase3Tests",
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
    public void TemporalAndEntityParser_ResolvesNaturalLanguageRangesAndIntents()
    {
        // Friday 2026-12-11 16:00 local
        var now = new DateTimeOffset(2026, 12, 11, 16, 0, 0, TimeSpan.Zero);

        ParsedRecallQuery q1 = SearchQueryEngine.ParseQuery("Tuesday afternoon PDF", now);
        Assert.True(q1.IsPdfIntent);
        Assert.NotNull(q1.StartUtcMs);
        Assert.NotNull(q1.EndUtcMs);
        DateTimeOffset start1 = DateTimeOffset.FromUnixTimeMilliseconds(q1.StartUtcMs.Value).ToOffset(TimeSpan.Zero);
        DateTimeOffset end1 = DateTimeOffset.FromUnixTimeMilliseconds(q1.EndUtcMs.Value).ToOffset(TimeSpan.Zero);
        Assert.Equal(DayOfWeek.Tuesday, start1.DayOfWeek);
        Assert.Equal(12, start1.Hour);
        Assert.Equal(17, end1.Hour);

        ParsedRecallQuery q2 = SearchQueryEngine.ParseQuery("yesterday morning GitHub repo", now);
        Assert.Equal("github.com", q2.PreferredDomain);
        DateTimeOffset start2 = DateTimeOffset.FromUnixTimeMilliseconds(q2.StartUtcMs!.Value).ToOffset(TimeSpan.Zero);
        Assert.Equal(10, start2.Day);
        Assert.Equal(6, start2.Hour);

        ParsedRecallQuery q3 = SearchQueryEngine.ParseQuery("last 2 hours VS Code is:pinned", now);
        Assert.Equal("Code.exe", q3.PreferredAppName);
        Assert.True(q3.PinnedOnly);
        Assert.Equal(now.AddHours(-2).ToUnixTimeMilliseconds(), q3.StartUtcMs);
    }

    [Fact]
    public void HybridSearch_FindsTuesdayAfternoonPdf_AndHandlesMisspelledFuzzyTerms()
    {
        Directory.CreateDirectory(_tempDir);
        string dbPath = Path.Combine(_tempDir, "search.db");
        var store = new SqliteRecallStore(dbPath);
        store.Initialize(seedDefaultPrivacyRules: false);

        var refNow = new DateTimeOffset(2026, 12, 11, 16, 0, 0, TimeSpan.Zero);
        long tuesdayAfternoonMs = new DateTimeOffset(2026, 12, 8, 14, 30, 0, TimeSpan.Zero).ToUnixTimeMilliseconds();
        long wednesdayMorningMs = new DateTimeOffset(2026, 12, 9, 9, 15, 0, TimeSpan.Zero).ToUnixTimeMilliseconds();

        long targetSnap = store.RecordSnapshotOrIncrementDwell(
            tuesdayAfternoonMs,
            "SumatraPDF.exe",
            "Architecture_Paper.pdf - SumatraPDF",
            @"C:\Tools\SumatraPDF.exe",
            @"C:\Docs\Architecture_Paper.pdf",
            0,
            Array.Empty<RecallTabEntry>(),
            25_000,
            breakDeduplicationChain: true);

        store.RecordSnapshotOrIncrementDwell(
            wednesdayMorningMs,
            "SumatraPDF.exe",
            "Other_Paper.pdf - SumatraPDF",
            @"C:\Tools\SumatraPDF.exe",
            @"C:\Docs\Other_Paper.pdf",
            0,
            Array.Empty<RecallTabEntry>(),
            15_000,
            breakDeduplicationChain: true);

        store.RecordSnapshotOrIncrementDwell(
            wednesdayMorningMs + 120_000,
            "chrome.exe",
            "SQLite Documentation — GitHub Repository",
            @"C:\Chrome\chrome.exe",
            null,
            0,
            [new RecallTabEntry(1, 0, "https://github.com/sqlite/sqlite", "https://github.com/sqlite/sqlite", "GitHub - sqlite", "github.com", true, 30_000)],
            30_000,
            breakDeduplicationChain: true);

        IReadOnlyList<RecallSearchHit> tuesdayPdfHits = SearchQueryEngine.Search(store, "Tuesday afternoon PDF", nowLocalOverride: refNow);
        Assert.Single(tuesdayPdfHits);
        Assert.Equal(targetSnap, tuesdayPdfHits[0].SnapshotId);

        // Typo fuzzy query ('githb' / 'sqllte') still resolves GitHub SQLite hit
        IReadOnlyList<RecallSearchHit> typoHits = SearchQueryEngine.Search(store, "githb sqllte", nowLocalOverride: refNow);
        Assert.Contains(typoHits, h => h.MatchedDomain == "github.com");
    }

    [Fact]
    public void HybridSearch_ExecutesUnder150MsOn50kRowDatabase()
    {
        Directory.CreateDirectory(_tempDir);
        string dbPath = Path.Combine(_tempDir, "bench50k.db");
        var store = new SqliteRecallStore(dbPath);
        store.Initialize(seedDefaultPrivacyRules: false);

        // Seed 50,000 snapshots + FTS entries in a single batch transaction
        long baseTs = new DateTimeOffset(2026, 12, 8, 8, 0, 0, TimeSpan.Zero).ToUnixTimeMilliseconds();
        using (var conn = new SqliteConnection($"Data Source={dbPath};Pooling=false"))
        {
            conn.Open();
            using SqliteCommand pragma = conn.CreateCommand();
            pragma.CommandText = "PRAGMA journal_mode=WAL; PRAGMA synchronous=NORMAL;";
            pragma.ExecuteNonQuery();

            using SqliteTransaction tx = conn.BeginTransaction();
            using SqliteCommand cmd = conn.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = """
                INSERT INTO snapshots (timestamp_utc, active_app_name, active_window_title, active_exe_path, active_doc_path, dwell_ms)
                VALUES ($ts, $app, $title, NULL, $doc, 5000);
                """;
            SqliteParameter pTs = cmd.Parameters.Add("$ts", SqliteType.Integer);
            SqliteParameter pApp = cmd.Parameters.Add("$app", SqliteType.Text);
            SqliteParameter pTitle = cmd.Parameters.Add("$title", SqliteType.Text);
            SqliteParameter pDoc = cmd.Parameters.Add("$doc", SqliteType.Text);

            for (int i = 0; i < 50_000; i++)
            {
                pTs.Value = baseTs + i * 2000L;
                if (i == 12_345)
                {
                    pApp.Value = "Code.exe";
                    pTitle.Value = "vulkan_compute_pipeline.shader - ProjectRewind";
                    pDoc.Value = @"C:\work\vulkan_compute_pipeline.shader";
                }
                else if (i == 24_000)
                {
                    pApp.Value = "SumatraPDF.exe";
                    pTitle.Value = "Rendering_Design_Spec.pdf";
                    pDoc.Value = @"C:\docs\Rendering_Design_Spec.pdf";
                }
                else
                {
                    pApp.Value = i % 2 == 0 ? "Code.exe" : "chrome.exe";
                    pTitle.Value = $"Routine Workspace File {i % 200} - Editor";
                    pDoc.Value = DBNull.Value;
                }

                cmd.ExecuteNonQuery();
            }

            tx.Commit();
        }

        // Warm once then time exact FTS + temporal queries on 50k rows
        _ = SearchQueryEngine.Search(store, "vulkan pipeline");

        var sw = Stopwatch.StartNew();
        IReadOnlyList<RecallSearchHit> hits = SearchQueryEngine.Search(store, "vulkan pipeline");
        sw.Stop();
        Assert.NotEmpty(hits);
        Assert.Contains(hits, h => h.ActiveWindowTitle.Contains("vulkan_compute_pipeline", StringComparison.OrdinalIgnoreCase));
        Assert.True(sw.ElapsedMilliseconds < 150, $"50k FTS search took {sw.ElapsedMilliseconds} ms (limit < 150 ms).");

        var swTypo = Stopwatch.StartNew();
        IReadOnlyList<RecallSearchHit> typoHits = SearchQueryEngine.Search(store, "vulkna pipelin");
        swTypo.Stop();
        Assert.True(swTypo.ElapsedMilliseconds < 150, $"50k fuzzy search took {swTypo.ElapsedMilliseconds} ms (limit < 150 ms).");
    }

    [Fact]
    public void TimelineBucket_Virtualizes24HourWindow_AndPinOverlayExtractsTags()
    {
        Directory.CreateDirectory(_tempDir);
        string dbPath = Path.Combine(_tempDir, "timeline.db");
        var store = new SqliteRecallStore(dbPath);
        store.Initialize(seedDefaultPrivacyRules: false);

        DateOnly day1 = new(2026, 12, 10);
        DateOnly day2 = new(2026, 12, 11);
        long day1Noon = new DateTimeOffset(day1.ToDateTime(new TimeOnly(12, 0)), TimeZoneInfo.Local.GetUtcOffset(day1.ToDateTime(new TimeOnly(12, 0)))).ToUnixTimeMilliseconds();
        long day2Noon = new DateTimeOffset(day2.ToDateTime(new TimeOnly(12, 0)), TimeZoneInfo.Local.GetUtcOffset(day2.ToDateTime(new TimeOnly(12, 0)))).ToUnixTimeMilliseconds();

        long s1 = store.RecordSnapshotOrIncrementDwell(day1Noon, "Code.exe", "File1.cs", null, null, 0, Array.Empty<RecallTabEntry>(), 10_000, true);
        store.AddPinnedMoment(s1, day1Noon, "Remember this #debug", "#debug");
        long s2 = store.RecordSnapshotOrIncrementDwell(day2Noon, "chrome.exe", "Docs", null, null, 0, Array.Empty<RecallTabEntry>(), 15_000, true);

        TimelineDayBucket bucket1 = store.GetTimelineDayBucket(day1);
        Assert.Single(bucket1.Snapshots);
        Assert.Equal(s1, bucket1.Snapshots[0].SnapshotId);
        Assert.True(bucket1.Snapshots[0].HasPin);
        Assert.Single(bucket1.PinnedMoments);

        TimelineDayBucket bucket2 = store.GetTimelineDayBucket(day2);
        Assert.Single(bucket2.Snapshots);
        Assert.Equal(s2, bucket2.Snapshots[0].SnapshotId);
        Assert.Empty(bucket2.PinnedMoments);

        (string note, string? tags) = PinMomentOverlayForm.ExtractNoteAndTags("Fixed C++ linker bug #cpp #sqlite #Cpp");
        Assert.Equal("Fixed C++ linker bug #cpp #sqlite #Cpp", note);
        Assert.Equal("#cpp,#sqlite", tags);

        Assert.True(TrayAppContext.TryParseHotkey("Ctrl+Shift+M", out uint mods, out uint vk));
        Assert.Equal(NativeMethods.ModControl | NativeMethods.ModShift | NativeMethods.ModNoRepeat, mods);
        Assert.Equal((uint)'M', vk);
    }
}
