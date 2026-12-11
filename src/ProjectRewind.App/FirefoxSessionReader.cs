using System.Buffers.Binary;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace ProjectRewind.App;

internal static class FirefoxSessionReader
{
    private const int MaxUncompressedBytes = 64 * 1024 * 1024;
    private static readonly byte[] MozLz4Magic = "mozLz40\0"u8.ToArray();

    internal static byte[] DecompressMozLz4(byte[] data)
    {
        ArgumentNullException.ThrowIfNull(data);

        if (data.Length < 12 || !data.AsSpan(0, 8).SequenceEqual(MozLz4Magic))
        {
            throw new InvalidDataException("Invalid mozLz40 header.");
        }

        int expectedSize = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(8, 4));
        if (expectedSize < 0 || expectedSize > MaxUncompressedBytes)
        {
            throw new InvalidDataException($"Invalid mozLz40 uncompressed size: {expectedSize}.");
        }

        if (expectedSize == 0)
        {
            return Array.Empty<byte>();
        }

        byte[] dst = new byte[expectedSize];
        int src = 12;
        int dstPos = 0;

        while (src < data.Length)
        {
            byte token = data[src++];
            int literalLen = token >> 4;
            if (literalLen == 15)
            {
                byte add;
                do
                {
                    if (src >= data.Length)
                    {
                        throw new InvalidDataException("Truncated LZ4 literal length.");
                    }

                    add = data[src++];
                    literalLen += add;
                } while (add == 255);
            }

            if (literalLen > data.Length - src || literalLen > dst.Length - dstPos)
            {
                throw new InvalidDataException("LZ4 literal length exceeds buffer bounds.");
            }

            Buffer.BlockCopy(data, src, dst, dstPos, literalLen);
            src += literalLen;
            dstPos += literalLen;

            if (src >= data.Length)
            {
                break;
            }

            if (src + 2 > data.Length)
            {
                throw new InvalidDataException("Truncated LZ4 match offset.");
            }

            int offset = data[src] | (data[src + 1] << 8);
            src += 2;
            if (offset <= 0 || offset > dstPos)
            {
                throw new InvalidDataException("Invalid LZ4 match offset.");
            }

            int matchLen = (token & 0x0F) + 4;
            if ((token & 0x0F) == 15)
            {
                byte add;
                do
                {
                    if (src >= data.Length)
                    {
                        throw new InvalidDataException("Truncated LZ4 match length.");
                    }

                    add = data[src++];
                    matchLen += add;
                } while (add == 255);
            }

            if (matchLen > dst.Length - dstPos)
            {
                throw new InvalidDataException("LZ4 match length exceeds output bounds.");
            }

            // Copy byte-by-byte so overlapping RLE matches (offset < matchLen) expand accurately.
            for (int i = 0; i < matchLen; i++)
            {
                dst[dstPos] = dst[dstPos - offset];
                dstPos++;
            }
        }

        if (dstPos != expectedSize)
        {
            throw new InvalidDataException($"LZ4 decompressed {dstPos} bytes, expected {expectedSize}.");
        }

        return dst;
    }

    internal static CapturedBrowserSession? ParseSessionJson(byte[] utf8Json)
    {
        if (utf8Json.Length == 0)
        {
            return null;
        }

        JsonNode? root;
        try
        {
            root = JsonNode.Parse(utf8Json);
        }
        catch (JsonException)
        {
            return null;
        }

        if (root?["windows"] is not JsonArray rawWindows || rawWindows.Count == 0)
        {
            return null;
        }

        var windows = new List<CapturedBrowserWindow>();

        foreach (JsonNode? winNode in rawWindows)
        {
            if (winNode is not JsonObject winObj)
            {
                continue;
            }

            if (winObj["isPrivate"]?.GetValue<bool>() == true)
            {
                continue;
            }

            if (winObj["tabs"] is not JsonArray rawTabs || rawTabs.Count == 0)
            {
                continue;
            }

            int selectedOneBased = ReadInt(winObj["selected"], 1);
            var tabs = new List<CapturedBrowserTab>();

            for (int i = 0; i < rawTabs.Count; i++)
            {
                if (rawTabs[i] is not JsonObject tabObj || tabObj["entries"] is not JsonArray entries || entries.Count == 0)
                {
                    continue;
                }

                int entryIdx = Math.Clamp(ReadInt(tabObj["index"], entries.Count) - 1, 0, entries.Count - 1);
                string? url = entries[entryIdx]?["url"]?.GetValue<string>();
                if (string.IsNullOrWhiteSpace(url) ||
                    url.StartsWith("about:sessionrestore", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                bool pinned = tabObj["pinned"]?.GetValue<bool>() == true;
                bool active = (i + 1) == selectedOneBased;
                tabs.Add(new CapturedBrowserTab(tabs.Count, url, active, pinned, ScrollX: 0, ScrollY: 0));
            }

            if (tabs.Count == 0)
            {
                continue;
            }

            int left = ReadInt(winObj["screenX"], 80);
            int top = ReadInt(winObj["screenY"], 60);
            int width = Math.Max(300, ReadInt(winObj["width"], 1200));
            int height = Math.Max(200, ReadInt(winObj["height"], 800));
            string state = NormalizeFirefoxState(winObj["sizemode"]?.GetValue<string>());

            windows.Add(new CapturedBrowserWindow(left, top, width, height, state, tabs));
        }

        return windows.Count > 0 ? new CapturedBrowserSession("firefox", windows) : null;
    }

    internal static CapturedBrowserSession? TryCaptureFromProfiles(string? appDataDir = null)
    {
        appDataDir ??= Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        if (string.IsNullOrWhiteSpace(appDataDir))
        {
            return null;
        }

        string profilesRoot = Path.Combine(appDataDir, "Mozilla", "Firefox", "Profiles");
        if (!Directory.Exists(profilesRoot))
        {
            return null;
        }

        var candidateFiles = new List<(string Path, DateTime LastWriteUtc)>();
        try
        {
            foreach (string profileDir in Directory.EnumerateDirectories(profilesRoot))
            {
                string[] relativePaths =
                [
                    Path.Combine("sessionstore-backups", "recovery.jsonlz4"),
                    Path.Combine("sessionstore-backups", "recovery.baklz4"),
                    Path.Combine("sessionstore-backups", "previous.jsonlz4"),
                    "sessionstore.jsonlz4"
                ];

                foreach (string rel in relativePaths)
                {
                    string full = Path.Combine(profileDir, rel);
                    if (File.Exists(full))
                    {
                        candidateFiles.Add((full, File.GetLastWriteTimeUtc(full)));
                    }
                }
            }
        }
        catch
        {
            return null;
        }

        foreach ((string path, _) in candidateFiles.OrderByDescending(c => c.LastWriteUtc))
        {
            try
            {
                byte[] compressed = ReadSharedBytes(path);
                byte[] jsonBytes = DecompressMozLz4(compressed);
                CapturedBrowserSession? parsed = ParseSessionJson(jsonBytes);
                if (parsed is not null && parsed.Windows.Count > 0)
                {
                    return parsed;
                }
            }
            catch
            {
                // Try older fallback session file if Firefox is mid-write on recovery.jsonlz4.
            }
        }

        return null;
    }

    private static byte[] ReadSharedBytes(string path)
    {
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var ms = new MemoryStream();
        fs.CopyTo(ms);
        return ms.ToArray();
    }

    private static int ReadInt(JsonNode? node, int fallback)
    {
        if (node is null)
        {
            return fallback;
        }

        try
        {
            return node.GetValue<int>();
        }
        catch
        {
            return int.TryParse(node.ToString(), out int parsed) ? parsed : fallback;
        }
    }

    private static string NormalizeFirefoxState(string? rawState) =>
        rawState?.Trim().ToLowerInvariant() switch
        {
            "maximized" => "maximized",
            "minimized" => "minimized",
            "fullscreen" => "fullscreen",
            _ => "normal"
        };
}
