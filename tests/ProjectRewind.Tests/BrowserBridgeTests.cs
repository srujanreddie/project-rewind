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
        Assert.True(BrowserBridge.IsSupportedBrowser("brave"));
        Assert.True(BrowserBridge.IsSupportedBrowser("vivaldi"));
        Assert.True(BrowserBridge.IsSupportedBrowser("opera"));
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
        Assert.True(BrowserBridge.IsBrowserRestoreCandidate(new CapturedBrowserSession("brave", [validWindow])));
        Assert.False(BrowserBridge.IsBrowserRestoreCandidate(null));
        Assert.False(BrowserBridge.IsBrowserRestoreCandidate(new CapturedBrowserSession("firefox", [validWindow])));
        Assert.False(BrowserBridge.IsBrowserRestoreCandidate(new CapturedBrowserSession("chrome", [])));
    }

    [Fact]
    public void FirefoxSessionReader_DecompressesMozLz4IncludingOverlappingMatchesAndParsesSessionJson()
    {
        const string json = """
        {
          "windows": [
            {
              "selected": 2,
              "screenX": 100,
              "screenY": 80,
              "width": 1280,
              "height": 840,
              "sizemode": "maximized",
              "tabs": [
                {
                  "index": 1,
                  "pinned": true,
                  "entries": [{ "url": "https://docs.python.org" }]
                },
                {
                  "index": 2,
                  "pinned": false,
                  "entries": [
                    { "url": "https://example.com/1" },
                    { "url": "https://github.com/trending" }
                  ]
                }
              ]
            },
            {
              "isPrivate": true,
              "selected": 1,
              "tabs": [
                { "index": 1, "entries": [{ "url": "https://secret.example.com" }] }
              ]
            }
          ]
        }
        """;

        CapturedBrowserSession? parsed = FirefoxSessionReader.ParseSessionJson(Encoding.UTF8.GetBytes(json));
        Assert.NotNull(parsed);
        Assert.Equal("firefox", parsed.Browser);
        Assert.Single(parsed.Windows);

        CapturedBrowserWindow win = parsed.Windows[0];
        Assert.Equal("maximized", win.State);
        Assert.Equal(2, win.Tabs.Count);
        Assert.True(win.Tabs[0].Pinned);
        Assert.False(win.Tabs[0].Active);
        Assert.Equal("https://docs.python.org", win.Tabs[0].Url);
        Assert.True(win.Tabs[1].Active);
        Assert.Equal("https://github.com/trending", win.Tabs[1].Url);

        // Verify raw mozLz40 decompression with literal + overlapping RLE match ("ABCD" + 6 repeats of "ABCD" -> 10 chars total = "ABCDABCDAB")
        byte[] mozLz4 =
        [
            .. "mozLz40\0"u8.ToArray(),
            10, 0, 0, 0,       // uncompressed length = 10
            0x42,              // 4 literals, match length = 2 + 4 = 6
            (byte)'A', (byte)'B', (byte)'C', (byte)'D',
            4, 0               // offset = 4 (overlaps when matchLen=6)
        ];

        byte[] decompressed = FirefoxSessionReader.DecompressMozLz4(mozLz4);
        Assert.Equal("ABCDABCDAB", Encoding.ASCII.GetString(decompressed));

        Assert.Throws<InvalidDataException>(() => FirefoxSessionReader.DecompressMozLz4("badheader1234"u8.ToArray()));
    }

    [Fact]
    public void ApplyChromiumRestoreFallback_AddsRestoreFlagOncePerBlankBrowserAndPreservesExplicitArgs()
    {
        var bounds = new BoundsRect(0, 0, 900, 700);
        var blankChrome1 = new CapturedWindow(@"C:\Program Files\Google\Chrome\Application\chrome.exe", null, false, null, bounds, NativeMethods.SwShowNormal);
        var blankChrome2 = new CapturedWindow(@"C:\Program Files\Google\Chrome\Application\chrome.exe", null, false, null, bounds, NativeMethods.SwShowNormal);
        var blankBrave = new CapturedWindow(@"C:\Program Files\BraveSoftware\Brave-Browser\Application\brave.exe", null, false, null, bounds, NativeMethods.SwShowNormal);
        var blankVivaldi = new CapturedWindow(@"C:\Users\Demo\AppData\Local\Vivaldi\Application\vivaldi.exe", null, false, null, bounds, NativeMethods.SwShowNormal);
        var blankOpera = new CapturedWindow(@"C:\Users\Demo\AppData\Local\Programs\Opera\opera.exe", null, false, null, bounds, NativeMethods.SwShowNormal);
        var chromeWithProfile = new CapturedWindow(@"C:\Program Files\Google\Chrome\Application\chrome.exe", "--profile-directory=\"Profile 1\"", false, null, bounds, NativeMethods.SwShowNormal);

        var restoredSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        CapturedWindow first = SessionRestorer.ApplyChromiumRestoreFallback(blankChrome1, restoredSet, out bool skip1);
        Assert.False(skip1);
        Assert.Equal("--restore-last-session", first.Arguments);

        _ = SessionRestorer.ApplyChromiumRestoreFallback(blankChrome2, restoredSet, out bool skip2);
        Assert.True(skip2);

        Assert.Equal("--restore-last-session", SessionRestorer.ApplyChromiumRestoreFallback(blankBrave, restoredSet, out bool skipBrave).Arguments);
        Assert.False(skipBrave);
        Assert.Equal("--restore-last-session", SessionRestorer.ApplyChromiumRestoreFallback(blankVivaldi, restoredSet, out bool skipVivaldi).Arguments);
        Assert.False(skipVivaldi);
        Assert.Equal("--restore-last-session", SessionRestorer.ApplyChromiumRestoreFallback(blankOpera, restoredSet, out bool skipOpera).Arguments);
        Assert.False(skipOpera);

        CapturedWindow withArgs = SessionRestorer.ApplyChromiumRestoreFallback(chromeWithProfile, restoredSet, out bool skip3);
        Assert.False(skip3);
        Assert.Equal("--profile-directory=\"Profile 1\"", withArgs.Arguments);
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
