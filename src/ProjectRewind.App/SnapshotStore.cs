using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace ProjectRewind.App;

internal sealed class SnapshotStore
{
    private const string DpapiProtectionName = "DPAPI-CurrentUser";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true
    };

    private static readonly JsonSerializerOptions CanonicalJsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = false
    };

    private readonly string _snapshotPath;
    private readonly Func<byte[], byte[]> _protect;
    private readonly Func<byte[], byte[]> _unprotect;
    private readonly SemaphoreSlim _saveLock = new(1, 1);

    private string? _lastSavedHash;

    public SnapshotStore()
        : this(GetDefaultSnapshotPath(), null, null)
    {
    }

    internal SnapshotStore(
        string snapshotPath,
        Func<byte[], byte[]>? protect = null,
        Func<byte[], byte[]>? unprotect = null)
    {
        _snapshotPath = snapshotPath;
        _protect = protect ?? DpapiProtect;
        _unprotect = unprotect ?? DpapiUnprotect;
    }

    internal string SnapshotPath => _snapshotPath;

    internal string SnapshotDirectory => Path.GetDirectoryName(_snapshotPath)
        ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ProjectRewind");

    internal static string GetDefaultSnapshotPath() =>
        Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "ProjectRewind",
            "snapshot.json");

    internal bool HasSnapshotFile() => File.Exists(_snapshotPath);

    internal static string ComputeCanonicalHash(SessionSnapshot snapshot)
    {
        var sortedWindows = snapshot.Windows
            .OrderBy(w => w.ExecutablePath, StringComparer.Ordinal)
            .ThenBy(w => w.Arguments ?? string.Empty, StringComparer.Ordinal)
            .ThenBy(w => w.CommandLineUnavailable)
            .ThenBy(w => w.Aumid ?? string.Empty, StringComparer.Ordinal)
            .ThenBy(w => w.NormalBounds.Left)
            .ThenBy(w => w.NormalBounds.Top)
            .ThenBy(w => w.NormalBounds.Width)
            .ThenBy(w => w.NormalBounds.Height)
            .ThenBy(w => w.ShowCmd)
            .ToArray();

        var sortedExplorers = snapshot.ExplorerWindows
            .OrderBy(e => e.FolderPath, StringComparer.Ordinal)
            .ThenBy(e => e.NormalBounds.Left)
            .ThenBy(e => e.NormalBounds.Top)
            .ThenBy(e => e.NormalBounds.Width)
            .ThenBy(e => e.NormalBounds.Height)
            .ThenBy(e => e.ShowCmd)
            .ToArray();

        var sortedBrowsers = (snapshot.Browsers ?? Array.Empty<CapturedBrowserSession>())
            .OrderBy(b => b.Browser, StringComparer.OrdinalIgnoreCase)
            .Select(b => new CapturedBrowserSession(
                b.Browser.ToLowerInvariant(),
                b.Windows
                    .Select(w => new CapturedBrowserWindow(
                        w.Left,
                        w.Top,
                        w.Width,
                        w.Height,
                        w.State,
                        w.Tabs.OrderBy(t => t.Index).ToArray()))
                    .OrderBy(w => w.Left)
                    .ThenBy(w => w.Top)
                    .ThenBy(w => w.Width)
                    .ThenBy(w => w.Height)
                    .ThenBy(w => w.State, StringComparer.Ordinal)
                    .ThenBy(w => w.Tabs.Count)
                    .ThenBy(w => w.Tabs.FirstOrDefault()?.Url ?? string.Empty, StringComparer.Ordinal)
                    .ToArray()))
            .ToArray();

        byte[] canonicalBytes = JsonSerializer.SerializeToUtf8Bytes(
            new { Windows = sortedWindows, ExplorerWindows = sortedExplorers, Browsers = sortedBrowsers },
            CanonicalJsonOptions);

        return Convert.ToHexString(SHA256.HashData(canonicalBytes));
    }

    internal bool SaveIfChanged(SessionSnapshot snapshot, bool force = false)
    {
        _saveLock.Wait();
        try
        {
            return SaveLocked(snapshot, force);
        }
        finally
        {
            _saveLock.Release();
        }
    }

    internal bool TrySaveWithTimeout(SessionSnapshot snapshot, int timeoutMs, bool force = false)
    {
        if (timeoutMs < 0)
        {
            timeoutMs = 0;
        }

        if (!_saveLock.Wait(timeoutMs))
        {
            return false;
        }

        try
        {
            return SaveLocked(snapshot, force);
        }
        finally
        {
            _saveLock.Release();
        }
    }

    internal SessionSnapshot? Load() => TryLoad(out SessionSnapshot? snapshot, out _) ? snapshot : null;

    internal bool TryLoad(out SessionSnapshot? snapshot, out string? error)
    {
        snapshot = null;
        error = null;

        if (!File.Exists(_snapshotPath))
        {
            return false;
        }

        try
        {
            byte[] envelopeBytes = File.ReadAllBytes(_snapshotPath);
            if (envelopeBytes.Length == 0)
            {
                error = "Snapshot file is empty.";
                return false;
            }

            SnapshotEnvelope? envelope = JsonSerializer.Deserialize<SnapshotEnvelope>(envelopeBytes, JsonOptions);
            if (envelope is null ||
                envelope.Version != 1 ||
                !envelope.Encrypted ||
                !string.Equals(envelope.Protection, DpapiProtectionName, StringComparison.Ordinal) ||
                string.IsNullOrWhiteSpace(envelope.Payload))
            {
                error = "Unsupported or malformed snapshot envelope.";
                return false;
            }

            byte[] cipherBytes = Convert.FromBase64String(envelope.Payload);
            byte[] plaintextBytes = _unprotect(cipherBytes);
            SessionSnapshot? decoded = JsonSerializer.Deserialize<SessionSnapshot>(plaintextBytes, JsonOptions);
            if (decoded is null)
            {
                error = "Decrypted snapshot payload is null.";
                return false;
            }

            snapshot = decoded;
            return true;
        }
        catch (Exception ex) when (ex is JsonException or FormatException or CryptographicException or Win32Exception or IOException or UnauthorizedAccessException)
        {
            error = ex.Message;
            return false;
        }
    }

    internal static byte[] DpapiProtect(byte[] plaintext)
    {
        if (plaintext.Length == 0)
        {
            throw new ArgumentException("Plaintext cannot be empty.", nameof(plaintext));
        }

        GCHandle handle = GCHandle.Alloc(plaintext, GCHandleType.Pinned);
        NativeMethods.DATA_BLOB outBlob = default;
        try
        {
            var inBlob = new NativeMethods.DATA_BLOB
            {
                cbData = (uint)plaintext.Length,
                pbData = handle.AddrOfPinnedObject()
            };

            if (!NativeMethods.CryptProtectData(
                ref inBlob,
                "ProjectRewindSnapshot",
                0,
                0,
                0,
                NativeMethods.CryptProtectUiForbidden,
                out outBlob))
            {
                throw new Win32Exception(Marshal.GetLastWin32Error());
            }

            byte[] cipher = new byte[outBlob.cbData];
            Marshal.Copy(outBlob.pbData, cipher, 0, cipher.Length);
            return cipher;
        }
        finally
        {
            if (outBlob.pbData != 0)
            {
                NativeMethods.LocalFree(outBlob.pbData);
            }

            handle.Free();
        }
    }

    internal static byte[] DpapiUnprotect(byte[] ciphertext)
    {
        if (ciphertext.Length == 0)
        {
            throw new CryptographicException("Ciphertext cannot be empty.");
        }

        GCHandle handle = GCHandle.Alloc(ciphertext, GCHandleType.Pinned);
        NativeMethods.DATA_BLOB outBlob = default;
        try
        {
            var inBlob = new NativeMethods.DATA_BLOB
            {
                cbData = (uint)ciphertext.Length,
                pbData = handle.AddrOfPinnedObject()
            };

            if (!NativeMethods.CryptUnprotectData(
                ref inBlob,
                0,
                0,
                0,
                0,
                NativeMethods.CryptProtectUiForbidden,
                out outBlob))
            {
                throw new Win32Exception(Marshal.GetLastWin32Error());
            }

            byte[] plain = new byte[outBlob.cbData];
            Marshal.Copy(outBlob.pbData, plain, 0, plain.Length);
            return plain;
        }
        finally
        {
            if (outBlob.pbData != 0)
            {
                NativeMethods.LocalFree(outBlob.pbData);
            }

            handle.Free();
        }
    }

    private bool SaveLocked(SessionSnapshot snapshot, bool force)
    {
        string hash = ComputeCanonicalHash(snapshot);
        if (!force && string.Equals(hash, _lastSavedHash, StringComparison.Ordinal))
        {
            return false;
        }

        string dir = SnapshotDirectory;
        Directory.CreateDirectory(dir);

        byte[] plaintextBytes = JsonSerializer.SerializeToUtf8Bytes(snapshot, JsonOptions);
        byte[] cipherBytes = _protect(plaintextBytes);

        var envelope = new SnapshotEnvelope(
            Version: 1,
            Encrypted: true,
            Protection: DpapiProtectionName,
            CapturedAtUtc: snapshot.CapturedAtUtc,
            Payload: Convert.ToBase64String(cipherBytes));

        byte[] envelopeBytes = JsonSerializer.SerializeToUtf8Bytes(envelope, JsonOptions);
        string tmpPath = Path.Combine(dir, $"{Path.GetFileName(_snapshotPath)}.{Environment.ProcessId}.tmp");

        try
        {
            using (var fs = new FileStream(
                tmpPath,
                FileMode.Create,
                FileAccess.Write,
                FileShare.None,
                4096,
                FileOptions.WriteThrough))
            {
                fs.Write(envelopeBytes);
                fs.Flush(flushToDisk: true);
            }

            if (File.Exists(_snapshotPath))
            {
                File.Replace(tmpPath, _snapshotPath, destinationBackupFileName: null, ignoreMetadataErrors: true);
            }
            else
            {
                File.Move(tmpPath, _snapshotPath, overwrite: true);
            }

            _lastSavedHash = hash;
            return true;
        }
        finally
        {
            if (File.Exists(tmpPath))
            {
                try
                {
                    File.Delete(tmpPath);
                }
                catch
                {
                    // Best-effort cleanup of temp file.
                }
            }
        }
    }
}
