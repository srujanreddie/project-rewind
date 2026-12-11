using System.Text;
using System.Text.Json;
using ProjectRewind.App;
using Xunit;

namespace ProjectRewind.Tests;

public sealed class SnapshotTests : IDisposable
{
    private readonly string _tempDir = Path.Combine(
        Path.GetTempPath(),
        "ProjectRewindTests",
        Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
        {
            Directory.Delete(_tempDir, recursive: true);
        }
    }

    [Fact]
    public void DpapiRoundTrip_WritesEncryptedEnvelopeWithoutPlaintextAndLoadsExactSnapshot()
    {
        string snapshotPath = Path.Combine(_tempDir, "snapshot.json");
        var store = new SnapshotStore(snapshotPath);

        const string secretExe = @"C:\Apps\SecretEditor\SuperSecretApp.exe";
        const string secretArgs = "--token=TopSecretValue123";
        const string secretFolder = @"C:\Users\Demo\ConfidentialFolder";

        var expected = new SessionSnapshot(
            CapturedAtUtc: new DateTimeOffset(2026, 5, 1, 12, 30, 0, TimeSpan.Zero),
            Windows:
            [
                new CapturedWindow(
                    ExecutablePath: secretExe,
                    Arguments: secretArgs,
                    CommandLineUnavailable: false,
                    Aumid: null,
                    NormalBounds: new BoundsRect(100, 120, 900, 640),
                    ShowCmd: NativeMethods.SwShowNormal),
                new CapturedWindow(
                    ExecutablePath: @"C:\Windows\System32\cmd.exe",
                    Arguments: null,
                    CommandLineUnavailable: true,
                    Aumid: null,
                    NormalBounds: new BoundsRect(20, 30, 800, 500),
                    ShowCmd: NativeMethods.SwShowMinimized),
                new CapturedWindow(
                    ExecutablePath: @"C:\Program Files\WindowsApps\Microsoft.WindowsNotepad_11.0_x64__8wekyb3d8bbwe\Notepad\Notepad.exe",
                    Arguments: null,
                    CommandLineUnavailable: false,
                    Aumid: "Microsoft.WindowsNotepad_8wekyb3d8bbwe!App",
                    NormalBounds: new BoundsRect(200, 150, 1000, 700),
                    ShowCmd: NativeMethods.SwShowMaximized)
            ],
            ExplorerWindows:
            [
                new CapturedExplorerWindow(
                    FolderPath: secretFolder,
                    NormalBounds: new BoundsRect(50, 60, 1100, 720),
                    ShowCmd: NativeMethods.SwShowNormal)
            ]);

        Assert.True(store.SaveIfChanged(expected));
        Assert.Empty(Directory.GetFiles(_tempDir, "*.tmp"));

        string rawText = File.ReadAllText(snapshotPath, Encoding.UTF8);
        Assert.DoesNotContain(secretExe, rawText, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(secretArgs, rawText, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(secretFolder, rawText, StringComparison.OrdinalIgnoreCase);

        using JsonDocument doc = JsonDocument.Parse(rawText);
        Assert.True(doc.RootElement.GetProperty("encrypted").GetBoolean());
        Assert.Equal("DPAPI-CurrentUser", doc.RootElement.GetProperty("protection").GetString());
        Assert.Equal(1, doc.RootElement.GetProperty("version").GetInt32());
        Assert.False(string.IsNullOrWhiteSpace(doc.RootElement.GetProperty("payload").GetString()));

        Assert.True(store.TryLoad(out SessionSnapshot? actual, out string? error));
        Assert.Null(error);
        Assert.NotNull(actual);
        Assert.Equal(expected.CapturedAtUtc, actual.CapturedAtUtc);
        Assert.Equal(expected.Windows, actual.Windows);
        Assert.Equal(expected.ExplorerWindows, actual.ExplorerWindows);
    }

    [Fact]
    public void TryLoad_HandlesMissingCorruptAndTamperedFilesGracefully()
    {
        string snapshotPath = Path.Combine(_tempDir, "snapshot.json");
        var store = new SnapshotStore(snapshotPath);

        // Missing file
        Assert.False(store.TryLoad(out SessionSnapshot? missing, out _));
        Assert.Null(missing);

        // Corrupt JSON
        Directory.CreateDirectory(_tempDir);
        File.WriteAllText(snapshotPath, "{corrupt-json", Encoding.UTF8);
        Assert.False(store.TryLoad(out SessionSnapshot? corrupt, out string? corruptError));
        Assert.Null(corrupt);
        Assert.False(string.IsNullOrWhiteSpace(corruptError));

        // Valid DPAPI file then tamper payload
        var snapshot = new SessionSnapshot(
            DateTimeOffset.UtcNow,
            [new CapturedWindow(@"C:\Tools\app.exe", null, false, null, new BoundsRect(0, 0, 500, 400), NativeMethods.SwShowNormal)],
            []);
        Assert.True(store.SaveIfChanged(snapshot));

        SnapshotEnvelope? envelope = JsonSerializer.Deserialize<SnapshotEnvelope>(
            File.ReadAllText(snapshotPath),
            new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase });
        Assert.NotNull(envelope);

        byte[] cipher = Convert.FromBase64String(envelope.Payload);
        cipher[^1] ^= 0xFF;
        var tampered = envelope with { Payload = Convert.ToBase64String(cipher) };
        File.WriteAllText(
            snapshotPath,
            JsonSerializer.Serialize(tampered, new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase }));

        Assert.False(store.TryLoad(out SessionSnapshot? decodedTampered, out string? tamperError));
        Assert.Null(decodedTampered);
        Assert.False(string.IsNullOrWhiteSpace(tamperError));
    }

    [Fact]
    public void SaveIfChanged_SkipsWriteWhenOnlyTimestampChangesAndRewritesOnStateChange()
    {
        string snapshotPath = Path.Combine(_tempDir, "snapshot.json");
        var store = new SnapshotStore(snapshotPath);

        var baseWindow = new CapturedWindow(
            @"C:\Tools\editor.exe",
            "--mode=fast",
            false,
            null,
            new BoundsRect(10, 20, 800, 600),
            NativeMethods.SwShowNormal);

        var snap1 = new SessionSnapshot(new DateTimeOffset(2026, 5, 1, 10, 0, 0, TimeSpan.Zero), [baseWindow], []);
        Assert.True(store.SaveIfChanged(snap1));

        DateTime sentinelTime = new(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        File.SetLastWriteTimeUtc(snapshotPath, sentinelTime);

        var snapOnlyTimeChanged = snap1 with { CapturedAtUtc = snap1.CapturedAtUtc.AddMinutes(5) };
        Assert.False(store.SaveIfChanged(snapOnlyTimeChanged));
        Assert.Equal(sentinelTime, File.GetLastWriteTimeUtc(snapshotPath));

        var snapBoundsChanged = snapOnlyTimeChanged with
        {
            Windows = [baseWindow with { NormalBounds = new BoundsRect(40, 50, 800, 600) }]
        };
        Assert.True(store.SaveIfChanged(snapBoundsChanged));
        Assert.True(File.GetLastWriteTimeUtc(snapshotPath) > sentinelTime);
        Assert.Empty(Directory.GetFiles(_tempDir, "*.tmp"));
    }

    [Fact]
    public async Task TrySaveWithTimeout_ReturnsFalseOnLockContentionWithoutThrowing()
    {
        string snapshotPath = Path.Combine(_tempDir, "snapshot.json");
        using var enteredProtect = new ManualResetEventSlim(false);
        using var releaseProtect = new ManualResetEventSlim(false);

        var store = new SnapshotStore(
            snapshotPath,
            protect: bytes =>
            {
                enteredProtect.Set();
                releaseProtect.Wait();
                return bytes;
            },
            unprotect: bytes => bytes);

        var snap1 = new SessionSnapshot(
            DateTimeOffset.UtcNow,
            [new CapturedWindow(@"C:\Tools\a.exe", null, false, null, new BoundsRect(0, 0, 400, 300), NativeMethods.SwShowNormal)],
            []);
        var snap2 = snap1 with
        {
            Windows = [new CapturedWindow(@"C:\Tools\b.exe", null, false, null, new BoundsRect(0, 0, 400, 300), NativeMethods.SwShowNormal)]
        };

        Task<bool> firstSave = Task.Run(() => store.SaveIfChanged(snap1));
        Assert.True(enteredProtect.Wait(TimeSpan.FromSeconds(5)));

        bool secondSaved = store.TrySaveWithTimeout(snap2, timeoutMs: 25);
        Assert.False(secondSaved);

        releaseProtect.Set();
        Assert.True(await firstSave);
    }

    [Fact]
    public void PromoteCurrentToPendingRestore_PreservesPreRestartSessionAcrossAutoSavesUntilCleared()
    {
        string snapshotPath = Path.Combine(_tempDir, "snapshot.json");
        var store = new SnapshotStore(snapshotPath);

        var preRestart = new SessionSnapshot(
            DateTimeOffset.UtcNow,
            [new CapturedWindow(@"C:\Tools\pre.exe", "\"C:\\work\\doc.txt\"", false, null, new BoundsRect(0, 0, 800, 600), NativeMethods.SwShowNormal)],
            []);
        Assert.True(store.SaveIfChanged(preRestart));

        SessionSnapshot? promoted = store.PromoteCurrentToPendingRestore();
        Assert.NotNull(promoted);
        Assert.True(store.HasPendingRestore());

        // Simulate 20s timer saving a different post-login window into snapshot.json.
        var postLogin = new SessionSnapshot(
            DateTimeOffset.UtcNow.AddSeconds(25),
            [new CapturedWindow(@"C:\Tools\new.exe", null, false, null, new BoundsRect(10, 10, 400, 300), NativeMethods.SwShowNormal)],
            []);
        Assert.True(store.SaveIfChanged(postLogin));

        Assert.True(store.TryLoadPendingRestore(out SessionSnapshot? pendingLoaded, out string? error));
        Assert.Null(error);
        Assert.NotNull(pendingLoaded);
        Assert.Equal(preRestart.Windows, pendingLoaded.Windows);

        store.ClearPendingRestore();
        Assert.False(store.HasPendingRestore());
    }

    [Fact]
    public void TryLoad_NormalizesNullCollectionsAndNullEntriesInSnapshotPayload()
    {
        Directory.CreateDirectory(_tempDir);
        string snapshotPath = Path.Combine(_tempDir, "snapshot.json");
        var store = new SnapshotStore(snapshotPath, static b => b, static b => b);

        byte[] rawJson = Encoding.UTF8.GetBytes("""
            {
              "capturedAtUtc": "2026-12-11T12:00:00Z",
              "windows": null,
              "explorerWindows": null,
              "browsers": [
                { "browser": "chrome", "windows": null },
                { "browser": "", "windows": [] }
              ]
            }
            """);

        var envelope = new SnapshotEnvelope(
            Version: 1,
            Encrypted: true,
            Protection: "DPAPI-CurrentUser",
            CapturedAtUtc: DateTimeOffset.UtcNow,
            Payload: Convert.ToBase64String(rawJson));
        File.WriteAllText(snapshotPath, JsonSerializer.Serialize(envelope, new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase
        }));

        Assert.True(store.TryLoad(out SessionSnapshot? loaded, out string? error));
        Assert.Null(error);
        Assert.NotNull(loaded);
        Assert.Empty(loaded.Windows);
        Assert.Empty(loaded.ExplorerWindows);
        Assert.Null(loaded.Browsers);
    }

    [Fact]
    public void AutoSaveHistory_KeepsAtMost30SnapshotsAndPreservesNamedWorkspaces()
    {
        string snapshotPath = Path.Combine(_tempDir, "snapshot.json");
        var store = new SnapshotStore(snapshotPath);

        var namedSnap = new SessionSnapshot(
            DateTimeOffset.UtcNow,
            [new CapturedWindow(@"C:\Tools\named.exe", null, false, null, new BoundsRect(0, 0, 500, 400), NativeMethods.SwShowNormal)],
            []);
        NamedWorkspace savedWorkspace = store.SaveWorkspace("KeepMe", namedSnap);

        DateTimeOffset start = new(2026, 12, 12, 1, 0, 0, TimeSpan.Zero);
        for (int i = 1; i <= 35; i++)
        {
            var snap = new SessionSnapshot(
                start.AddSeconds(i),
                [new CapturedWindow($@"C:\Tools\app{i}.exe", null, false, null, new BoundsRect(i, i, 400, 300), NativeMethods.SwShowNormal)],
                []);
            Assert.True(store.SaveIfChanged(snap));
        }

        IReadOnlyList<AutoSaveHistoryEntry> history = store.ListAutoSaveHistory();
        Assert.Equal(SnapshotStore.MaxAutoSaveHistoryCount, history.Count);
        Assert.Equal(30, Directory.GetFiles(store.AutoSavesDirectory, "*.json").Length);
        Assert.Equal(@"C:\Tools\app35.exe", history[0].Snapshot.Windows[0].ExecutablePath);
        Assert.Equal(@"C:\Tools\app6.exe", history[^1].Snapshot.Windows[0].ExecutablePath);

        IReadOnlyList<NamedWorkspace> workspaces = store.ListWorkspaces();
        Assert.Single(workspaces);
        Assert.Equal(savedWorkspace.Id, workspaces[0].Id);
        Assert.Equal("KeepMe", workspaces[0].Name);
    }
}
