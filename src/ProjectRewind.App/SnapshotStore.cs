using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace ProjectRewind.App;

internal sealed class SnapshotStore
{
    private const string DpapiProtectionName = "DPAPI-CurrentUser";
    internal const int MaxAutoSaveHistoryCount = 30;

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
    private readonly int _maxAutoSaveHistory;
    private readonly SemaphoreSlim _saveLock = new(1, 1);

    private string? _lastSavedHash;
    private long _historySeq;

    public SnapshotStore()
        : this(GetDefaultSnapshotPath(), null, null, MaxAutoSaveHistoryCount)
    {
    }

    internal SnapshotStore(
        string snapshotPath,
        Func<byte[], byte[]>? protect = null,
        Func<byte[], byte[]>? unprotect = null,
        int maxAutoSaveHistory = MaxAutoSaveHistoryCount)
    {
        _snapshotPath = snapshotPath;
        _protect = protect ?? DpapiProtect;
        _unprotect = unprotect ?? DpapiUnprotect;
        _maxAutoSaveHistory = Math.Max(1, maxAutoSaveHistory);
    }

    internal string SnapshotPath => _snapshotPath;

    internal string PendingRestorePath => Path.Combine(SnapshotDirectory, "pending-restore.json");

    internal string WorkspacesDirectory => Path.Combine(SnapshotDirectory, "workspaces");

    internal string AutoSavesDirectory => Path.Combine(SnapshotDirectory, "autosaves");

    internal string SnapshotDirectory => Path.GetDirectoryName(_snapshotPath)
        ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ProjectRewind");

    internal static string GetDefaultSnapshotPath() =>
        Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "ProjectRewind",
            "snapshot.json");

    internal bool HasSnapshotFile() => File.Exists(_snapshotPath);

    internal bool HasPendingRestore() => File.Exists(PendingRestorePath);

    internal SessionSnapshot? PromoteCurrentToPendingRestore()
    {
        if (!TryLoad(out SessionSnapshot? current, out _) || current is null || IsSnapshotEmpty(current))
        {
            return null;
        }

        _saveLock.Wait();
        try
        {
            WriteSnapshotEnvelopeLocked(PendingRestorePath, current);
            return current;
        }
        catch
        {
            return current;
        }
        finally
        {
            _saveLock.Release();
        }
    }

    internal bool TryLoadPendingRestore(out SessionSnapshot? snapshot, out string? error)
        => TryLoadFromPath(PendingRestorePath, out snapshot, out error);

    internal void ClearPendingRestore()
    {
        _saveLock.Wait();
        try
        {
            if (File.Exists(PendingRestorePath))
            {
                File.Delete(PendingRestorePath);
            }
        }
        catch
        {
            // Best-effort cleanup.
        }
        finally
        {
            _saveLock.Release();
        }
    }

    internal static SessionSnapshot NormalizeSnapshot(SessionSnapshot snapshot)
    {
        CapturedWindow[] windows = (snapshot.Windows ?? Array.Empty<CapturedWindow>())
            .Where(w => w is not null && !string.IsNullOrWhiteSpace(w.ExecutablePath) && w.NormalBounds is not null)
            .ToArray();

        CapturedExplorerWindow[] explorers = (snapshot.ExplorerWindows ?? Array.Empty<CapturedExplorerWindow>())
            .Where(e => e is not null && !string.IsNullOrWhiteSpace(e.FolderPath) && e.NormalBounds is not null)
            .ToArray();

        CapturedBrowserSession[]? browsers = snapshot.Browsers is null
            ? null
            : snapshot.Browsers
                .Where(b => b is not null && !string.IsNullOrWhiteSpace(b.Browser))
                .Select(b => new CapturedBrowserSession(
                    b.Browser,
                    (b.Windows ?? Array.Empty<CapturedBrowserWindow>())
                        .Where(w => w is not null)
                        .Select(w => new CapturedBrowserWindow(
                            w.Left,
                            w.Top,
                            w.Width,
                            w.Height,
                            string.IsNullOrWhiteSpace(w.State) ? "normal" : w.State,
                            (w.Tabs ?? Array.Empty<CapturedBrowserTab>())
                                .Where(t => t is not null && t.Url is not null)
                                .ToArray()))
                        .ToArray()))
                .Where(b => b.Windows.Count > 0)
                .ToArray();

        return snapshot with
        {
            Windows = windows,
            ExplorerWindows = explorers,
            Browsers = browsers is { Length: > 0 } ? browsers : null
        };
    }

    internal static bool IsSnapshotEmpty(SessionSnapshot snapshot)
        => snapshot.Windows.Count == 0 &&
           snapshot.ExplorerWindows.Count == 0 &&
           (snapshot.Browsers is null || snapshot.Browsers.Count == 0);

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
            .ThenBy(w => w.WindowTitle ?? string.Empty, StringComparer.Ordinal)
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
        => TryLoadFromPath(_snapshotPath, out snapshot, out error);

    internal IReadOnlyList<AutoSaveHistoryEntry> ListAutoSaveHistory()
    {
        try
        {
            if (!Directory.Exists(AutoSavesDirectory))
            {
                return Array.Empty<AutoSaveHistoryEntry>();
            }

            var results = new List<AutoSaveHistoryEntry>();
            foreach (string filePath in Directory.EnumerateFiles(AutoSavesDirectory, "*.json", SearchOption.TopDirectoryOnly)
                         .OrderByDescending(f => Path.GetFileName(f), StringComparer.Ordinal))
            {
                if (results.Count >= _maxAutoSaveHistory)
                {
                    break;
                }

                string id = Path.GetFileNameWithoutExtension(filePath);
                if (TryLoadFromPath(filePath, out SessionSnapshot? snap, out _) && snap is not null)
                {
                    results.Add(new AutoSaveHistoryEntry(id, snap));
                }
            }

            return results;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return Array.Empty<AutoSaveHistoryEntry>();
        }
    }

    internal IReadOnlyList<NamedWorkspace> ListWorkspaces()
    {
        try
        {
            if (!Directory.Exists(WorkspacesDirectory))
            {
                return Array.Empty<NamedWorkspace>();
            }

            var results = new List<NamedWorkspace>();
            foreach (string filePath in Directory.EnumerateFiles(WorkspacesDirectory, "*.json", SearchOption.TopDirectoryOnly))
            {
                string id = Path.GetFileNameWithoutExtension(filePath);
                if (!TryLoadWorkspaceByPath(filePath, id, out NamedWorkspace? workspace) || workspace is null)
                {
                    continue;
                }

                results.Add(workspace);
            }

            return results
                .OrderByDescending(w => w.Snapshot.CapturedAtUtc)
                .ThenBy(w => w.Name, StringComparer.OrdinalIgnoreCase)
                .ToArray();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return Array.Empty<NamedWorkspace>();
        }
    }

    internal NamedWorkspace SaveWorkspace(string name, SessionSnapshot snapshot, string? existingId = null)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        string trimmedName = (name ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(trimmedName))
        {
            throw new ArgumentException("Workspace name cannot be empty.", nameof(name));
        }

        _saveLock.Wait();
        try
        {
            Directory.CreateDirectory(WorkspacesDirectory);
            string id = !string.IsNullOrWhiteSpace(existingId)
                ? ValidateWorkspaceId(existingId)
                : ResolveOrAllocateWorkspaceIdLocked(trimmedName);

            string targetPath = ResolveWorkspacePath(id);
            var payload = new WorkspacePayload(trimmedName, snapshot);
            byte[] plaintextBytes = JsonSerializer.SerializeToUtf8Bytes(payload, JsonOptions);
            WriteEnvelopeLocked(targetPath, snapshot.CapturedAtUtc, plaintextBytes);
            return new NamedWorkspace(id, trimmedName, snapshot);
        }
        finally
        {
            _saveLock.Release();
        }
    }

    internal NamedWorkspace? RenameWorkspace(string id, string newName)
    {
        string trimmedName = (newName ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(trimmedName))
        {
            throw new ArgumentException("Workspace name cannot be empty.", nameof(newName));
        }

        string safeId = ValidateWorkspaceId(id);
        string targetPath = ResolveWorkspacePath(safeId);

        _saveLock.Wait();
        try
        {
            if (!TryLoadWorkspaceByPath(targetPath, safeId, out NamedWorkspace? existing) || existing is null)
            {
                return null;
            }

            var updatedPayload = new WorkspacePayload(trimmedName, existing.Snapshot);
            byte[] plaintextBytes = JsonSerializer.SerializeToUtf8Bytes(updatedPayload, JsonOptions);
            WriteEnvelopeLocked(targetPath, existing.Snapshot.CapturedAtUtc, plaintextBytes);
            return existing with { Name = trimmedName };
        }
        finally
        {
            _saveLock.Release();
        }
    }

    internal bool DeleteWorkspace(string id)
    {
        string safeId = ValidateWorkspaceId(id);
        string targetPath = ResolveWorkspacePath(safeId);

        _saveLock.Wait();
        try
        {
            if (!File.Exists(targetPath))
            {
                return false;
            }

            File.Delete(targetPath);
            return true;
        }
        finally
        {
            _saveLock.Release();
        }
    }

    private bool TryLoadFromPath(string path, out SessionSnapshot? snapshot, out string? error)
    {
        snapshot = null;
        if (!TryReadDecryptedPayload(path, out byte[]? plaintextBytes, out error) || plaintextBytes is null)
        {
            return false;
        }

        try
        {
            SessionSnapshot? decoded = JsonSerializer.Deserialize<SessionSnapshot>(plaintextBytes, JsonOptions);
            if (decoded is null)
            {
                error = "Decrypted snapshot payload is null.";
                return false;
            }

            snapshot = NormalizeSnapshot(decoded);
            return true;
        }
        catch (JsonException ex)
        {
            error = ex.Message;
            return false;
        }
    }

    private bool TryLoadWorkspaceByPath(string path, string id, out NamedWorkspace? workspace)
    {
        workspace = null;
        if (!TryReadDecryptedPayload(path, out byte[]? plaintextBytes, out _) || plaintextBytes is null)
        {
            return false;
        }

        try
        {
            WorkspacePayload? payload = JsonSerializer.Deserialize<WorkspacePayload>(plaintextBytes, JsonOptions);
            if (payload is null || string.IsNullOrWhiteSpace(payload.Name) || payload.Snapshot is null)
            {
                return false;
            }

            workspace = new NamedWorkspace(id, payload.Name.Trim(), NormalizeSnapshot(payload.Snapshot));
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private bool TryReadDecryptedPayload(string path, out byte[]? plaintextBytes, out string? error)
    {
        plaintextBytes = null;
        error = null;

        if (!File.Exists(path))
        {
            return false;
        }

        try
        {
            byte[] envelopeBytes = File.ReadAllBytes(path);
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
            plaintextBytes = _unprotect(cipherBytes);
            return true;
        }
        catch (Exception ex) when (ex is JsonException or FormatException or CryptographicException or Win32Exception or IOException or UnauthorizedAccessException)
        {
            error = ex.Message;
            return false;
        }
    }

    private string ResolveOrAllocateWorkspaceIdLocked(string workspaceName)
    {
        if (Directory.Exists(WorkspacesDirectory))
        {
            foreach (string filePath in Directory.EnumerateFiles(WorkspacesDirectory, "*.json", SearchOption.TopDirectoryOnly))
            {
                string id = Path.GetFileNameWithoutExtension(filePath);
                if (TryLoadWorkspaceByPath(filePath, id, out NamedWorkspace? existing) &&
                    existing is not null &&
                    string.Equals(existing.Name, workspaceName, StringComparison.OrdinalIgnoreCase))
                {
                    return id;
                }
            }
        }

        var slugChars = new List<char>(workspaceName.Length);
        foreach (char ch in workspaceName.ToLowerInvariant())
        {
            if (char.IsAsciiLetterOrDigit(ch))
            {
                slugChars.Add(ch);
            }
            else if (ch is ' ' or '-' or '_' && (slugChars.Count == 0 || slugChars[^1] != '-'))
            {
                slugChars.Add('-');
            }
        }

        string slug = new string(slugChars.ToArray()).Trim('-');
        if (string.IsNullOrWhiteSpace(slug))
        {
            slug = "workspace";
        }
        if (slug.Length > 40)
        {
            slug = slug[..40].TrimEnd('-');
        }

        string candidate = slug;
        int suffix = 2;
        while (File.Exists(ResolveWorkspacePath(candidate)))
        {
            candidate = $"{slug}-{suffix++}";
        }

        return candidate;
    }

    private static string ValidateWorkspaceId(string id)
    {
        if (string.IsNullOrWhiteSpace(id) ||
            id.Contains('/') ||
            id.Contains('\\') ||
            id.Contains("..", StringComparison.Ordinal) ||
            id.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
        {
            throw new ArgumentException("Invalid workspace identifier.", nameof(id));
        }

        return id;
    }

    private string ResolveWorkspacePath(string safeId)
    {
        string fullRoot = Path.GetFullPath(WorkspacesDirectory);
        string fullPath = Path.GetFullPath(Path.Combine(fullRoot, $"{safeId}.json"));
        if (!fullPath.StartsWith(fullRoot + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException("Workspace path escapes workspaces directory.", nameof(safeId));
        }

        return fullPath;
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

        WriteSnapshotEnvelopeLocked(_snapshotPath, snapshot);
        _lastSavedHash = hash;
        if (!IsSnapshotEmpty(snapshot))
        {
            SaveAutoSaveHistoryLocked(snapshot);
        }
        return true;
    }

    private void SaveAutoSaveHistoryLocked(SessionSnapshot snapshot)
    {
        try
        {
            Directory.CreateDirectory(AutoSavesDirectory);
            long seq = Interlocked.Increment(ref _historySeq);
            string fileName = $"autosave-{snapshot.CapturedAtUtc.UtcDateTime:yyyyMMdd-HHmmssfff}-{seq:D6}.json";
            string historyPath = Path.Combine(AutoSavesDirectory, fileName);
            WriteSnapshotEnvelopeLocked(historyPath, snapshot);

            string[] files = Directory.GetFiles(AutoSavesDirectory, "*.json", SearchOption.TopDirectoryOnly)
                .OrderByDescending(f => Path.GetFileName(f), StringComparer.Ordinal)
                .ToArray();

            for (int i = _maxAutoSaveHistory; i < files.Length; i++)
            {
                try
                {
                    File.Delete(files[i]);
                }
                catch
                {
                    // Best-effort pruning of old auto-save history files.
                }
            }
        }
        catch
        {
            // Never fail primary snapshot save if history pruning hits an I/O error.
        }
    }

    private void WriteSnapshotEnvelopeLocked(string targetPath, SessionSnapshot snapshot)
    {
        byte[] plaintextBytes = JsonSerializer.SerializeToUtf8Bytes(snapshot, JsonOptions);
        WriteEnvelopeLocked(targetPath, snapshot.CapturedAtUtc, plaintextBytes);
    }

    private void WriteEnvelopeLocked(string targetPath, DateTimeOffset capturedAtUtc, byte[] plaintextBytes)
    {
        string dir = Path.GetDirectoryName(targetPath) ?? SnapshotDirectory;
        Directory.CreateDirectory(dir);

        byte[] cipherBytes = _protect(plaintextBytes);

        var envelope = new SnapshotEnvelope(
            Version: 1,
            Encrypted: true,
            Protection: DpapiProtectionName,
            CapturedAtUtc: capturedAtUtc,
            Payload: Convert.ToBase64String(cipherBytes));

        byte[] envelopeBytes = JsonSerializer.SerializeToUtf8Bytes(envelope, JsonOptions);
        string tmpPath = Path.Combine(dir, $"{Path.GetFileName(targetPath)}.{Environment.ProcessId}.tmp");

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

            if (File.Exists(targetPath))
            {
                File.Replace(tmpPath, targetPath, destinationBackupFileName: null, ignoreMetadataErrors: true);
            }
            else
            {
                File.Move(tmpPath, targetPath, overwrite: true);
            }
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
