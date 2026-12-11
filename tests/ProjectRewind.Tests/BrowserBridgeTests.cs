using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ProjectRewind.App;
using Xunit;

namespace ProjectRewind.Tests;

public sealed class BrowserBridgeTests : IDisposable
{
    private readonly string _tempDir = Path.Combine(
        Path.GetTempPath(),
        "ProjectRewindBridgeTests",
        Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
        {
            Directory.Delete(_tempDir, recursive: true);
        }
    }

    [Fact]
    public async Task WriteAndReadFrameAsync_RoundTripsUtf8FramesHandlesEofAndEnforcesMaxBytes()
    {
        byte[] payload = Encoding.UTF8.GetBytes("{\"type\":\"hello\",\"text\":\"café 🚀\"}");
        using var ms = new MemoryStream();

        await BrowserBridge.WriteFrameAsync(ms, payload, maxBytes: 1024);

        byte[] raw = ms.ToArray();
        Assert.Equal(4 + payload.Length, raw.Length);
        Assert.Equal((uint)payload.Length, BinaryPrimitives.ReadUInt32LittleEndian(raw.AsSpan(0, 4)));

        ms.Position = 0;
        byte[]? readBack = await BrowserBridge.ReadFrameAsync(ms, maxBytes: 1024);
        Assert.Equal(payload, readBack);

        // Clean EOF returns null
        Assert.Null(await BrowserBridge.ReadFrameAsync(ms, maxBytes: 1024));

        // Outgoing oversized payload throws InvalidDataException
        await Assert.ThrowsAsync<InvalidDataException>(
            () => BrowserBridge.WriteFrameAsync(new MemoryStream(), new byte[128], maxBytes: 64));

        // Incoming header claiming length > maxBytes throws InvalidDataException
        byte[] oversizedHeader = new byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(oversizedHeader, 200);
        await Assert.ThrowsAsync<InvalidDataException>(
            () => BrowserBridge.ReadFrameAsync(new MemoryStream(oversizedHeader), maxBytes: 64));
    }

    [Fact]
    public void BuildHostManifestJson_AndExtensionManifestKeyMatchExpectedExtensionId()
    {
        const string exePath = @"C:\Program Files\ProjectRewind\ProjectRewind.App.exe";
        string hostJson = BrowserBridge.BuildHostManifestJson(exePath);

        using JsonDocument hostDoc = JsonDocument.Parse(hostJson);
        Assert.Equal(BrowserBridge.HostName, hostDoc.RootElement.GetProperty("name").GetString());
        Assert.Equal("stdio", hostDoc.RootElement.GetProperty("type").GetString());
        Assert.Equal(exePath, hostDoc.RootElement.GetProperty("path").GetString());

        string[] origins = hostDoc.RootElement
            .GetProperty("allowed_origins")
            .EnumerateArray()
            .Select(e => e.GetString()!)
            .ToArray();
        Assert.Contains($"chrome-extension://{BrowserBridge.ExtensionId}/", origins);

        string extensionManifestPath = FindRepoFile("ProjectRewind.Extension", "manifest.json");
        using JsonDocument extDoc = JsonDocument.Parse(File.ReadAllText(extensionManifestPath));
        string spkiBase64 = extDoc.RootElement.GetProperty("key").GetString()!;
        byte[] der = Convert.FromBase64String(spkiBase64);
        byte[] sha = SHA256.HashData(der);

        var idBuilder = new StringBuilder(32);
        for (int i = 0; i < 16; i++)
        {
            idBuilder.Append((char)('a' + (sha[i] >> 4)));
            idBuilder.Append((char)('a' + (sha[i] & 0xF)));
        }

        Assert.Equal(BrowserBridge.ExtensionId, idBuilder.ToString());
    }

    [Fact]
    public void SnapshotStore_RoundTripsBrowsersViaDpapiAndNormalizesNullVsEmptyInCanonicalHash()
    {
        string snapshotPath = Path.Combine(_tempDir, "snapshot.json");
        var store = new SnapshotStore(snapshotPath);

        var baseTime = new DateTimeOffset(2026, 6, 1, 8, 0, 0, TimeSpan.Zero);
        var snapNullBrowsers = new SessionSnapshot(baseTime, [], [], Browsers: null);
        var snapEmptyBrowsers = new SessionSnapshot(baseTime, [], [], Browsers: Array.Empty<CapturedBrowserSession>());

        Assert.Equal(
            SnapshotStore.ComputeCanonicalHash(snapNullBrowsers),
            SnapshotStore.ComputeCanonicalHash(snapEmptyBrowsers));

        var tab1 = new CapturedBrowserTab(0, "https://example.com/docs", Active: false, Pinned: true, ScrollX: 0, ScrollY: 420);
        var tab2 = new CapturedBrowserTab(1, "https://github.com", Active: true, Pinned: false, ScrollX: 12, ScrollY: 980);
        var chromeSession = new CapturedBrowserSession(
            "chrome",
            [new CapturedBrowserWindow(100, 80, 1280, 860, "normal", [tab1, tab2])]);

        var snapWithBrowser = new SessionSnapshot(baseTime, [], [], Browsers: [chromeSession]);
        Assert.True(store.SaveIfChanged(snapWithBrowser));
        Assert.True(store.TryLoad(out SessionSnapshot? loaded, out string? error));
        Assert.Null(error);
        Assert.NotNull(loaded);
        Assert.NotNull(loaded.Browsers);
        Assert.Equal([chromeSession], loaded.Browsers);

        var snapScrollChanged = new SessionSnapshot(
            baseTime,
            [],
            [],
            Browsers:
            [
                chromeSession with
                {
                    Windows =
                    [
                        chromeSession.Windows[0] with
                        {
                            Tabs = [tab1 with { ScrollY = 421 }, tab2]
                        }
                    ]
                }
            ]);

        Assert.NotEqual(
            SnapshotStore.ComputeCanonicalHash(snapWithBrowser),
            SnapshotStore.ComputeCanonicalHash(snapScrollChanged));
    }

    [Fact]
    public void SupportedBrowserAndRestoreCandidateChecks_MatchExpectedRules()
    {
        Assert.True(BrowserBridge.IsSupportedBrowser("chrome"));
        Assert.True(BrowserBridge.IsSupportedBrowser("EDGE"));
        Assert.False(BrowserBridge.IsSupportedBrowser("firefox"));
        Assert.False(BrowserBridge.IsSupportedBrowser(null));

        var validWindow = new CapturedBrowserWindow(
            0,
            0,
            1000,
            700,
            "normal",
            [new CapturedBrowserTab(0, "https://example.com", true, false, 0, 0)]);

        Assert.True(BrowserBridge.IsBrowserRestoreCandidate(new CapturedBrowserSession("chrome", [validWindow])));
        Assert.True(BrowserBridge.IsBrowserRestoreCandidate(new CapturedBrowserSession("edge", [validWindow])));
        Assert.False(BrowserBridge.IsBrowserRestoreCandidate(null));
        Assert.False(BrowserBridge.IsBrowserRestoreCandidate(new CapturedBrowserSession("firefox", [validWindow])));
        Assert.False(BrowserBridge.IsBrowserRestoreCandidate(new CapturedBrowserSession("chrome", [])));
    }

    private static string FindRepoFile(params string[] relativeParts)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            string candidate = Path.Combine(new[] { dir.FullName }.Concat(relativeParts).ToArray());
            if (File.Exists(candidate))
            {
                return candidate;
            }

            dir = dir.Parent;
        }

        throw new FileNotFoundException($"Could not locate {Path.Combine(relativeParts)} from {AppContext.BaseDirectory}.");
    }
}
