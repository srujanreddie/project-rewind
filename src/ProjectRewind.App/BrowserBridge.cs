using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO.Pipes;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;

namespace ProjectRewind.App;

internal static class BrowserBridge
{
    internal const string ExtensionId = "lcnmejplmiofjkkkahilelfplfdofbom";
    internal const string HostName = "com.projectrewind.host";
    internal const string PipeName = "ProjectRewind.BrowserBridge";
    internal const int MaxIncomingFrameBytes = 64 * 1024 * 1024;
    internal const int MaxOutgoingFrameBytes = 1024 * 1024;

    private static readonly JsonSerializerOptions IndentedJsonOptions = new()
    {
        WriteIndented = true
    };

    internal static string BuildHostManifestJson(string exePath)
    {
        var manifest = new
        {
            name = HostName,
            description = "Project Rewind Browser Bridge",
            path = exePath,
            type = "stdio",
            allowed_origins = new[] { $"chrome-extension://{ExtensionId}/" }
        };

        return JsonSerializer.Serialize(manifest, IndentedJsonOptions);
    }

    internal static bool IsSupportedBrowser(string? browser)
        => string.Equals(browser, "chrome", StringComparison.OrdinalIgnoreCase) ||
           string.Equals(browser, "edge", StringComparison.OrdinalIgnoreCase) ||
           string.Equals(browser, "brave", StringComparison.OrdinalIgnoreCase) ||
           string.Equals(browser, "vivaldi", StringComparison.OrdinalIgnoreCase) ||
           string.Equals(browser, "opera", StringComparison.OrdinalIgnoreCase);

    internal static bool IsBrowserRestoreCandidate(CapturedBrowserSession? session)
        => session is not null &&
           IsSupportedBrowser(session.Browser) &&
           session.Windows.Count > 0;

    internal static void EnsureNativeMessagingRegistered(string? exePath = null, string? localAppData = null)
    {
        exePath ??= Environment.ProcessPath;
        if (string.IsNullOrWhiteSpace(exePath))
        {
            return;
        }

        localAppData ??= Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (string.IsNullOrWhiteSpace(localAppData))
        {
            return;
        }

        try
        {
            string dir = Path.Combine(localAppData, "ProjectRewind");
            Directory.CreateDirectory(dir);
            string manifestPath = Path.Combine(dir, $"{HostName}.json");
            string json = BuildHostManifestJson(exePath);
            File.WriteAllText(manifestPath, json, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

            RegisterNativeMessagingHostKey($@"Software\Google\Chrome\NativeMessagingHosts\{HostName}", manifestPath);
            RegisterNativeMessagingHostKey($@"Software\Microsoft\Edge\NativeMessagingHosts\{HostName}", manifestPath);
            RegisterNativeMessagingHostKey($@"Software\BraveSoftware\Brave-Browser\NativeMessagingHosts\{HostName}", manifestPath);
            RegisterNativeMessagingHostKey($@"Software\Vivaldi\NativeMessagingHosts\{HostName}", manifestPath);
        }
        catch
        {
            // Keep tray startup resilient if filesystem/registry writes are restricted.
        }
    }

    private static void RegisterNativeMessagingHostKey(string subKeyPath, string manifestPath)
    {
        try
        {
            using RegistryKey? key = Registry.CurrentUser.CreateSubKey(subKeyPath, writable: true);
            key?.SetValue(null, manifestPath, RegistryValueKind.String);
        }
        catch
        {
            // Ignore registry restrictions cleanly.
        }
    }

    internal static Task WriteFrameAsync(Stream stream, byte[] payload, CancellationToken cancellationToken = default)
        => WriteFrameAsync(stream, payload, MaxIncomingFrameBytes, cancellationToken);

    internal static async Task WriteFrameAsync(
        Stream stream,
        byte[] payload,
        int maxBytes,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(stream);
        ArgumentNullException.ThrowIfNull(payload);

        if (payload.Length == 0 || payload.Length > maxBytes)
        {
            throw new InvalidDataException($"Native messaging frame size {payload.Length} exceeds valid range 1..{maxBytes}.");
        }

        byte[] header = new byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(header, (uint)payload.Length);
        await stream.WriteAsync(header, cancellationToken).ConfigureAwait(false);
        await stream.WriteAsync(payload, cancellationToken).ConfigureAwait(false);
        await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
    }

    internal static Task<byte[]?> ReadFrameAsync(Stream stream, CancellationToken cancellationToken = default)
        => ReadFrameAsync(stream, MaxIncomingFrameBytes, cancellationToken);

    internal static async Task<byte[]?> ReadFrameAsync(
        Stream stream,
        int maxBytes,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(stream);

        byte[] header = new byte[4];
        int offset = 0;
        while (offset < 4)
        {
            int n = await stream.ReadAsync(header.AsMemory(offset, 4 - offset), cancellationToken).ConfigureAwait(false);
            if (n == 0)
            {
                if (offset == 0)
                {
                    return null;
                }

                throw new EndOfStreamException("Unexpected EOF while reading 4-byte frame header.");
            }

            offset += n;
        }

        uint length = BinaryPrimitives.ReadUInt32LittleEndian(header);
        if (length == 0 || length > (uint)maxBytes)
        {
            throw new InvalidDataException($"Native messaging frame size {length} exceeds valid range 1..{maxBytes}.");
        }

        byte[] payload = new byte[length];
        await stream.ReadExactlyAsync(payload, cancellationToken).ConfigureAwait(false);
        return payload;
    }

    internal static void RunNativeMessagingRelay()
    {
        nint stdInHandle = NativeMethods.GetStdHandle(NativeMethods.StdInputHandle);
        nint stdOutHandle = NativeMethods.GetStdHandle(NativeMethods.StdOutputHandle);
        if (stdInHandle == 0 || stdInHandle == -1 || stdOutHandle == 0 || stdOutHandle == -1)
        {
            return;
        }

        using var stdInSafe = new SafeFileHandle(stdInHandle, ownsHandle: false);
        using var stdOutSafe = new SafeFileHandle(stdOutHandle, ownsHandle: false);
        // Browser stdio anonymous pipes do not have FILE_FLAG_OVERLAPPED; open synchronously.
        using var stdIn = new FileStream(stdInSafe, FileAccess.Read, bufferSize: 4096, isAsync: false);
        using var stdOut = new FileStream(stdOutSafe, FileAccess.Write, bufferSize: 4096, isAsync: false);

        using var cts = new CancellationTokenSource();
        using var pipe = new NamedPipeClientStream(
            ".",
            PipeName,
            PipeDirection.InOut,
            PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);

        try
        {
            pipe.ConnectAsync(5000, cts.Token).GetAwaiter().GetResult();
        }
        catch
        {
            return;
        }

        Task inToPipe = Task.Run(async () =>
        {
            try
            {
                while (!cts.IsCancellationRequested)
                {
                    byte[]? frame = await ReadFrameAsync(stdIn, MaxIncomingFrameBytes, cts.Token).ConfigureAwait(false);
                    if (frame is null)
                    {
                        break;
                    }

                    await WriteFrameAsync(pipe, frame, MaxIncomingFrameBytes, cts.Token).ConfigureAwait(false);
                }
            }
            catch
            {
                // Clean exit on EOF/broken pipe.
            }
        });

        Task pipeToOut = Task.Run(async () =>
        {
            try
            {
                while (!cts.IsCancellationRequested)
                {
                    byte[]? frame = await ReadFrameAsync(pipe, MaxOutgoingFrameBytes, cts.Token).ConfigureAwait(false);
                    if (frame is null)
                    {
                        break;
                    }

                    await WriteFrameAsync(stdOut, frame, MaxOutgoingFrameBytes, cts.Token).ConfigureAwait(false);
                }
            }
            catch
            {
                // Clean exit on EOF/broken pipe.
            }
        });

        // Do not block on synchronous stdIn.Read once either side closes.
        Task.WhenAny(inToPipe, pipeToOut).GetAwaiter().GetResult();
        cts.Cancel();
    }
}

internal sealed class BrowserBridgeServer : IDisposable
{
    private static readonly JsonSerializerOptions WireJsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true
    };

    internal static byte[] SerializeV2PauseState(RecordingStatusInfo status)
    {
        var envelope = new
        {
            version = "2.0",
            type = "PAUSE_STATE",
            timestamp_utc = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
            payload = new
            {
                status = status.WireStatus,
                reason = status.Reason
            }
        };

        return JsonSerializer.SerializeToUtf8Bytes(envelope, WireJsonOptions);
    }

    private readonly ConcurrentDictionary<long, ClientConnection> _connections = new();
    private readonly ConcurrentDictionary<string, ClientConnection> _activeByBrowser = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, CapturedBrowserSession> _cachedSessions = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, TaskCompletionSource<CapturedBrowserSession>> _pendingCaptures = new();
    private readonly ConcurrentDictionary<string, TaskCompletionSource<bool>> _pendingRestoreAcks = new();
    private readonly ConcurrentDictionary<string, PendingBrowserRestore> _pendingRestores = new(StringComparer.OrdinalIgnoreCase);
    private readonly CancellationTokenSource _cts = new();

    private RecordingStatusInfo _currentRecordingStatus = new(RecordingState.Active);
    private IReadOnlyList<PrivacyRule> _currentPrivacyRules = Array.Empty<PrivacyRule>();
    private long _nextConnectionId;
    private long _nextReqId;
    private int _started;
    private volatile bool _disposed;

    public event EventHandler<CapturedBrowserSession>? BrowserActivityReceived;
    public event EventHandler? PauseToggleRequested;
    public event EventHandler<V2PinRequestArgs>? PinRequested;
    public event EventHandler? OpenAppRequested;
    public event EventHandler<IReadOnlyList<PrivacyRule>>? PrivacyRulesSyncRequested;

    internal sealed record V2PinRequestArgs(
        string Note,
        string Tags,
        CapturedBrowserSession? Session,
        long TimestampUtcMs);

    public void Start()
    {
        if (_disposed || Interlocked.CompareExchange(ref _started, 1, 0) != 0)
        {
            return;
        }

        _ = Task.Run(AcceptLoopAsync);
    }

    public bool IsBrowserConnected(string browser)
        => !string.IsNullOrWhiteSpace(browser) &&
           _activeByBrowser.TryGetValue(browser, out ClientConnection? conn) &&
           conn.IsConnected;

    public IReadOnlyList<string> GetConnectedBrowsers()
        => _activeByBrowser
            .Where(kvp => kvp.Value.IsConnected)
            .Select(kvp => kvp.Key)
            .OrderBy(k => k, StringComparer.OrdinalIgnoreCase)
            .ToArray();

    public IReadOnlyList<CapturedBrowserSession> GetCachedBrowserSessions()
        => _cachedSessions.Values
            .OrderBy(s => s.Browser, StringComparer.OrdinalIgnoreCase)
            .ToArray();

    internal async Task BroadcastPauseStateAsync(RecordingStatusInfo status)
    {
        _currentRecordingStatus = status;
        if (_disposed)
        {
            return;
        }

        byte[] payload = SerializeV2PauseState(status);
        ClientConnection[] conns = _activeByBrowser.Values.Where(c => c.IsConnected).ToArray();
        foreach (ClientConnection conn in conns)
        {
            try
            {
                await conn.SendFrameAsync(payload, BrowserBridge.MaxOutgoingFrameBytes, _cts.Token).ConfigureAwait(false);
            }
            catch
            {
                // Ignore transient disconnect while broadcasting pause state.
            }
        }
    }

    internal static byte[] SerializeV2RestoreWorkspace(
        string reqId,
        IReadOnlyList<CapturedBrowserWindow> windows,
        string timestampLabel,
        bool useTabGroup = true)
    {
        var envelope = new
        {
            version = "2.0",
            type = "RESTORE_WORKSPACE",
            reqId,
            timestamp_utc = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
            payload = new
            {
                timestampLabel,
                useTabGroup,
                windows
            }
        };

        return JsonSerializer.SerializeToUtf8Bytes(envelope, WireJsonOptions);
    }

    internal static byte[] SerializeV2PrivacyRulesSync(IReadOnlyList<PrivacyRule> rules)
    {
        var extRules = rules
            .Where(r => !string.Equals(r.RuleType, PrivacyRuleTypes.AppExe, StringComparison.OrdinalIgnoreCase))
            .Select(r => new
            {
                id = r.Id,
                ruleType = r.RuleType,
                pattern = r.Pattern,
                isEnabled = r.IsEnabled
            })
            .ToArray();

        var envelope = new
        {
            version = "2.0",
            type = "PRIVACY_RULES_SYNC",
            timestamp_utc = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
            payload = new { rules = extRules }
        };

        return JsonSerializer.SerializeToUtf8Bytes(envelope, WireJsonOptions);
    }

    internal async Task BroadcastPrivacyRulesAsync(IReadOnlyList<PrivacyRule> rules)
    {
        _currentPrivacyRules = rules;
        if (_disposed)
        {
            return;
        }

        byte[] payload = SerializeV2PrivacyRulesSync(rules);
        foreach (ClientConnection conn in _activeByBrowser.Values.Where(c => c.IsConnected).ToArray())
        {
            try
            {
                await conn.SendFrameAsync(payload, BrowserBridge.MaxOutgoingFrameBytes, _cts.Token).ConfigureAwait(false);
            }
            catch
            {
                // Ignore transient disconnect.
            }
        }
    }

    internal async Task<int> RestoreWorkspaceWithTabGroupAsync(
        IReadOnlyList<CapturedBrowserWindow> windows,
        string timestampLabel,
        bool useTabGroup = true,
        string? preferredBrowser = null,
        CancellationToken cancellationToken = default)
    {
        if (_disposed || windows.Count == 0)
        {
            return 0;
        }

        ClientConnection? conn = null;
        if (!string.IsNullOrWhiteSpace(preferredBrowser))
        {
            _activeByBrowser.TryGetValue(preferredBrowser, out conn);
        }

        conn ??= _activeByBrowser.Values.FirstOrDefault(c => c.IsConnected);
        if (conn is { IsConnected: true })
        {
            return await PushWorkspaceToConnectionAsync(conn, windows, timestampLabel, useTabGroup, cancellationToken)
                .ConfigureAwait(false);
        }

        string browserToLaunch = !string.IsNullOrWhiteSpace(preferredBrowser) && BrowserBridge.IsSupportedBrowser(preferredBrowser)
            ? preferredBrowser.ToLowerInvariant()
            : "chrome";

        var session = new CapturedBrowserSession(browserToLaunch, windows);
        var pending = new PendingBrowserRestore(
            session,
            DateTimeOffset.UtcNow.AddSeconds(15),
            new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously),
            TimestampLabel: timestampLabel,
            UseTabGroup: useTabGroup);
        _pendingRestores[browserToLaunch] = pending;

        if (!TryLaunchBrowser(browserToLaunch))
        {
            _pendingRestores.TryRemove(browserToLaunch, out _);
            return 0;
        }

        using var delayCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        Task delayTask = Task.Delay(15000, delayCts.Token);
        Task completed = await Task.WhenAny(pending.Completion.Task, delayTask).ConfigureAwait(false);
        if (ReferenceEquals(completed, pending.Completion.Task))
        {
            delayCts.Cancel();
            return await pending.Completion.Task.ConfigureAwait(false);
        }

        return 0;
    }

    private async Task<int> PushWorkspaceToConnectionAsync(
        ClientConnection conn,
        IReadOnlyList<CapturedBrowserWindow> windows,
        string timestampLabel,
        bool useTabGroup,
        CancellationToken cancellationToken)
    {
        string reqId = $"wsp-{Interlocked.Increment(ref _nextReqId)}";
        var ackTcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        _pendingRestoreAcks[reqId] = ackTcs;

        try
        {
            byte[] payload = SerializeV2RestoreWorkspace(reqId, windows, timestampLabel, useTabGroup);
            await conn.SendFrameAsync(payload, BrowserBridge.MaxOutgoingFrameBytes, cancellationToken).ConfigureAwait(false);

            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            Task delayTask = Task.Delay(15_000, timeoutCts.Token);
            Task completed = await Task.WhenAny(ackTcs.Task, delayTask).ConfigureAwait(false);
            if (ReferenceEquals(completed, ackTcs.Task))
            {
                timeoutCts.Cancel();
                return await ackTcs.Task.ConfigureAwait(false) ? windows.Count : 0;
            }
        }
        catch
        {
            // Clean failure fallback.
        }
        finally
        {
            _pendingRestoreAcks.TryRemove(reqId, out _);
        }

        return 0;
    }

    public async Task<IReadOnlyList<CapturedBrowserSession>> CaptureBrowsersAsync(
        int timeoutMs,
        CancellationToken cancellationToken = default)
    {
        if (_disposed || timeoutMs <= 0)
        {
            return GetCachedBrowserSessions();
        }

        ClientConnection[] activeConnections = _activeByBrowser.Values.ToArray();
        var results = new Dictionary<string, CapturedBrowserSession>(StringComparer.OrdinalIgnoreCase);

        if (activeConnections.Length > 0)
        {
            var captureTasks = activeConnections
                .Select(conn => CaptureFromConnectionAsync(conn, timeoutMs, cancellationToken))
                .ToArray();

            CapturedBrowserSession?[] live = await Task.WhenAll(captureTasks).ConfigureAwait(false);
            foreach (CapturedBrowserSession? session in live)
            {
                if (session is not null)
                {
                    results[session.Browser] = session;
                }
            }
        }

        foreach ((string browser, CapturedBrowserSession cached) in _cachedSessions)
        {
            if (results.ContainsKey(browser))
            {
                continue;
            }

            // Retain cached state while the browser is running (e.g. SW reconnect),
            // but drop stale state if the browser was explicitly closed.
            if (IsBrowserProcessRunning(browser))
            {
                results[browser] = cached;
            }
            else
            {
                _cachedSessions.TryRemove(browser, out _);
            }
        }

        return results.Values
            .OrderBy(s => s.Browser, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    public async Task<int> RestoreBrowsersAsync(
        IReadOnlyList<CapturedBrowserSession>? browsers,
        CancellationToken cancellationToken = default)
    {
        if (_disposed || browsers is null || browsers.Count == 0)
        {
            return 0;
        }

        int totalRestored = 0;

        foreach (CapturedBrowserSession session in browsers)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!BrowserBridge.IsBrowserRestoreCandidate(session))
            {
                continue;
            }

            string browser = session.Browser.ToLowerInvariant();
            if (_activeByBrowser.TryGetValue(browser, out ClientConnection? conn) && conn.IsConnected)
            {
                totalRestored += await PushWindowsToConnectionAsync(conn, session.Windows, cancellationToken)
                    .ConfigureAwait(false);
                continue;
            }

            var pending = new PendingBrowserRestore(
                session,
                DateTimeOffset.UtcNow.AddSeconds(15),
                new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously));
            _pendingRestores[browser] = pending;

            if (!TryLaunchBrowser(browser))
            {
                _pendingRestores.TryRemove(browser, out _);
                continue;
            }

            using var delayCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            Task delayTask = Task.Delay(15000, delayCts.Token);
            Task completed = await Task.WhenAny(pending.Completion.Task, delayTask).ConfigureAwait(false);
            if (ReferenceEquals(completed, pending.Completion.Task))
            {
                delayCts.Cancel();
                totalRestored += await pending.Completion.Task.ConfigureAwait(false);
            }
        }

        return totalRestored;
    }

    private async Task AcceptLoopAsync()
    {
        while (!_cts.IsCancellationRequested)
        {
            NamedPipeServerStream? pipe = null;
            try
            {
                pipe = new NamedPipeServerStream(
                    BrowserBridge.PipeName,
                    PipeDirection.InOut,
                    NamedPipeServerStream.MaxAllowedServerInstances,
                    PipeTransmissionMode.Byte,
                    PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);

                await pipe.WaitForConnectionAsync(_cts.Token).ConfigureAwait(false);
                long connId = Interlocked.Increment(ref _nextConnectionId);
                var conn = new ClientConnection(connId, pipe);
                _connections[connId] = conn;
                _ = Task.Run(() => HandleConnectionAsync(conn));
                pipe = null;
            }
            catch (OperationCanceledException)
            {
                pipe?.Dispose();
                break;
            }
            catch
            {
                pipe?.Dispose();
                try
                {
                    await Task.Delay(250, _cts.Token).ConfigureAwait(false);
                }
                catch
                {
                    break;
                }
            }
        }
    }

    private async Task HandleConnectionAsync(ClientConnection conn)
    {
        try
        {
            while (!_cts.IsCancellationRequested && conn.Pipe.IsConnected)
            {
                byte[]? frame = await BrowserBridge.ReadFrameAsync(
                    conn.Pipe,
                    BrowserBridge.MaxIncomingFrameBytes,
                    _cts.Token).ConfigureAwait(false);

                if (frame is null)
                {
                    break;
                }

                await ProcessIncomingFrameAsync(conn, frame).ConfigureAwait(false);
            }
        }
        catch
        {
            // Connection closed or invalid frame; clean up in finally.
        }
        finally
        {
            _connections.TryRemove(conn.ConnectionId, out _);
            if (!string.IsNullOrEmpty(conn.Browser) &&
                _activeByBrowser.TryGetValue(conn.Browser, out ClientConnection? current) &&
                current.ConnectionId == conn.ConnectionId)
            {
                _activeByBrowser.TryRemove(new KeyValuePair<string, ClientConnection>(conn.Browser, current));
            }

            conn.Dispose();
        }
    }

    private Task ProcessIncomingFrameAsync(ClientConnection conn, byte[] frame)
    {
        JsonNode? root;
        try
        {
            root = JsonNode.Parse(frame);
        }
        catch (JsonException)
        {
            return Task.CompletedTask;
        }

        string? type = root?["type"]?.GetValue<string>();
        if (string.IsNullOrWhiteSpace(type))
        {
            return Task.CompletedTask;
        }

        switch (type)
        {
            case "hello":
                HandleHello(conn, root!);
                break;
            case "capture_result":
                HandleCaptureResult(root!);
                break;
            case "restore_result":
                HandleRestoreResult(root!);
                break;
            case "RESTORE_WORKSPACE_RESULT":
                HandleRestoreWorkspaceResult(root!);
                break;
            case "TAB_SNAPSHOT":
                HandleV2TabSnapshot(conn, root!);
                break;
            case "PIN_REQUEST":
                HandleV2PinRequest(conn, root!);
                break;
            case "OPEN_APP":
                OpenAppRequested?.Invoke(this, EventArgs.Empty);
                break;
            case "PRIVACY_RULES_SYNC":
                HandleV2PrivacyRulesSync(root!);
                break;
            case "PAUSE_STATE":
                PauseToggleRequested?.Invoke(this, EventArgs.Empty);
                break;
            case "PING":
                _ = SendPongAndStatusAsync(conn);
                break;
        }

        return Task.CompletedTask;
    }

    private async Task SendPongAndStatusAsync(ClientConnection conn)
    {
        try
        {
            byte[] payload = SerializeV2PauseState(_currentRecordingStatus);
            await conn.SendFrameAsync(payload, BrowserBridge.MaxOutgoingFrameBytes, _cts.Token).ConfigureAwait(false);
            if (_currentPrivacyRules.Count > 0)
            {
                byte[] rulesPayload = SerializeV2PrivacyRulesSync(_currentPrivacyRules);
                await conn.SendFrameAsync(rulesPayload, BrowserBridge.MaxOutgoingFrameBytes, _cts.Token).ConfigureAwait(false);
            }
        }
        catch
        {
            // Ignore transient disconnect.
        }
    }

    private void HandleV2TabSnapshot(ClientConnection conn, JsonNode root)
    {
        JsonNode? payload = root["payload"];
        string? browser = (payload?["browser"]?.GetValue<string>() ?? conn.Browser)?.Trim().ToLowerInvariant();
        if (!BrowserBridge.IsSupportedBrowser(browser))
        {
            return;
        }

        List<CapturedBrowserWindow>? windows = null;
        try
        {
            JsonNode? winsNode = payload?["windows"];
            if (winsNode is JsonArray arr)
            {
                windows = new List<CapturedBrowserWindow>();
                foreach (JsonNode? winNode in arr)
                {
                    if (winNode is null)
                    {
                        continue;
                    }

                    bool incognito = winNode["incognito"]?.GetValue<bool>() ?? false;
                    if (incognito)
                    {
                        continue;
                    }

                    var parsedTabs = new List<CapturedBrowserTab>();
                    if (winNode["tabs"] is JsonArray tabArr)
                    {
                        foreach (JsonNode? tabNode in tabArr)
                        {
                            if (tabNode is null)
                            {
                                continue;
                            }

                            if (tabNode["incognito"]?.GetValue<bool>() ?? false)
                            {
                                continue;
                            }

                            int index = tabNode["index"]?.GetValue<int>() ?? parsedTabs.Count;
                            string url = tabNode["url"]?.GetValue<string>() ?? string.Empty;
                            string? title = tabNode["title"]?.GetValue<string>();
                            bool active = tabNode["active"]?.GetValue<bool>() ?? false;
                            bool pinned = tabNode["pinned"]?.GetValue<bool>() ?? false;
                            int scrollX = tabNode["scrollX"]?.GetValue<int>() ?? 0;
                            int scrollY = tabNode["scrollY"]?.GetValue<int>() ?? 0;
                            parsedTabs.Add(new CapturedBrowserTab(index, url, active, pinned, scrollX, scrollY, title));
                        }
                    }

                    int left = winNode["left"]?.GetValue<int>() ?? 0;
                    int top = winNode["top"]?.GetValue<int>() ?? 0;
                    int width = winNode["width"]?.GetValue<int>() ?? 1024;
                    int height = winNode["height"]?.GetValue<int>() ?? 768;
                    string state = winNode["state"]?.GetValue<string>() ?? "normal";
                    windows.Add(new CapturedBrowserWindow(left, top, width, height, state, parsedTabs));
                }
            }
        }
        catch
        {
            return;
        }

        if (windows is null)
        {
            return;
        }

        var session = new CapturedBrowserSession(browser!, windows);
        _cachedSessions[browser!] = session;
        BrowserActivityReceived?.Invoke(this, session);
    }

    private void HandleV2PinRequest(ClientConnection conn, JsonNode root)
    {
        JsonNode? payload = root["payload"];
        string note = payload?["note"]?.GetValue<string>() ?? "Pinned from browser";
        string tags = payload?["tags"]?.GetValue<string>() ?? string.Empty;
        long ts = root["timestamp_utc"]?.GetValue<long>() ?? DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        string? browser = (payload?["browser"]?.GetValue<string>() ?? conn.Browser)?.Trim().ToLowerInvariant();

        CapturedBrowserSession? session = null;
        if (BrowserBridge.IsSupportedBrowser(browser) && payload?["windows"] is JsonArray arr)
        {
            var wins = new List<CapturedBrowserWindow>();
            foreach (JsonNode? winNode in arr)
            {
                if (winNode is null || (winNode["incognito"]?.GetValue<bool>() ?? false))
                {
                    continue;
                }

                var parsedTabs = new List<CapturedBrowserTab>();
                if (winNode["tabs"] is JsonArray tabArr)
                {
                    foreach (JsonNode? tNode in tabArr)
                    {
                        if (tNode is null || (tNode["incognito"]?.GetValue<bool>() ?? false))
                        {
                            continue;
                        }

                        parsedTabs.Add(new CapturedBrowserTab(
                            tNode["index"]?.GetValue<int>() ?? parsedTabs.Count,
                            tNode["url"]?.GetValue<string>() ?? string.Empty,
                            tNode["active"]?.GetValue<bool>() ?? false,
                            tNode["pinned"]?.GetValue<bool>() ?? false,
                            tNode["scrollX"]?.GetValue<int>() ?? 0,
                            tNode["scrollY"]?.GetValue<int>() ?? 0,
                            tNode["title"]?.GetValue<string>()));
                    }
                }

                wins.Add(new CapturedBrowserWindow(
                    winNode["left"]?.GetValue<int>() ?? 0,
                    winNode["top"]?.GetValue<int>() ?? 0,
                    winNode["width"]?.GetValue<int>() ?? 1024,
                    winNode["height"]?.GetValue<int>() ?? 768,
                    winNode["state"]?.GetValue<string>() ?? "normal",
                    parsedTabs));
            }

            session = new CapturedBrowserSession(browser!, wins);
            _cachedSessions[browser!] = session;
        }

        PinRequested?.Invoke(this, new V2PinRequestArgs(note, tags, session, ts));
    }

    private void HandleV2PrivacyRulesSync(JsonNode root)
    {
        if (root["payload"]?["rules"] is not JsonArray arr)
        {
            return;
        }

        var rules = new List<PrivacyRule>();
        foreach (JsonNode? node in arr)
        {
            if (node is null)
            {
                continue;
            }

            string? ruleType = node["ruleType"]?.GetValue<string>();
            string? pattern = node["pattern"]?.GetValue<string>();
            bool isEnabled = node["isEnabled"]?.GetValue<bool>() ?? true;
            if (!string.IsNullOrWhiteSpace(ruleType) && !string.IsNullOrWhiteSpace(pattern))
            {
                rules.Add(new PrivacyRule(node["id"]?.GetValue<long>() ?? 0, ruleType, pattern, isEnabled));
            }
        }

        PrivacyRulesSyncRequested?.Invoke(this, rules);
    }

    private void HandleRestoreWorkspaceResult(JsonNode root)
    {
        string? reqId = root["reqId"]?.GetValue<string>();
        if (string.IsNullOrEmpty(reqId))
        {
            return;
        }

        bool ok = root["payload"]?["ok"]?.GetValue<bool>() ?? false;
        if (_pendingRestoreAcks.TryRemove(reqId, out TaskCompletionSource<bool>? tcs))
        {
            tcs.TrySetResult(ok);
        }
    }

    private void HandleHello(ClientConnection conn, JsonNode root)
    {
        string? browser = root["browser"]?.GetValue<string>()?.Trim().ToLowerInvariant();
        if (!BrowserBridge.IsSupportedBrowser(browser))
        {
            return;
        }

        conn.Browser = browser!;
        _activeByBrowser[browser!] = conn;

        _ = SendPongAndStatusAsync(conn);

        if (_pendingRestores.TryRemove(browser!, out PendingBrowserRestore? pending) &&
            DateTimeOffset.UtcNow <= pending.ExpiresAtUtc)
        {
            _ = Task.Run(async () =>
            {
                try
                {
                    int restored = !string.IsNullOrWhiteSpace(pending.TimestampLabel)
                        ? await PushWorkspaceToConnectionAsync(conn, pending.Session.Windows, pending.TimestampLabel, pending.UseTabGroup, _cts.Token)
                            .ConfigureAwait(false)
                        : await PushWindowsToConnectionAsync(conn, pending.Session.Windows, _cts.Token)
                            .ConfigureAwait(false);
                    pending.Completion.TrySetResult(restored);
                }
                catch
                {
                    pending.Completion.TrySetResult(0);
                }
            });
        }
    }

    private void HandleCaptureResult(JsonNode root)
    {
        string? reqId = root["reqId"]?.GetValue<string>();
        string? browser = root["browser"]?.GetValue<string>()?.Trim().ToLowerInvariant();
        if (!BrowserBridge.IsSupportedBrowser(browser))
        {
            return;
        }

        List<CapturedBrowserWindow>? windows;
        try
        {
            windows = root["windows"]?.Deserialize<List<CapturedBrowserWindow>>(WireJsonOptions);
        }
        catch (JsonException)
        {
            windows = null;
        }

        var session = new CapturedBrowserSession(
            browser!,
            (IReadOnlyList<CapturedBrowserWindow>?)windows ?? Array.Empty<CapturedBrowserWindow>());
        _cachedSessions[browser!] = session;

        if (!string.IsNullOrEmpty(reqId) &&
            _pendingCaptures.TryRemove(reqId, out TaskCompletionSource<CapturedBrowserSession>? tcs))
        {
            tcs.TrySetResult(session);
        }
    }

    private void HandleRestoreResult(JsonNode root)
    {
        string? reqId = root["reqId"]?.GetValue<string>();
        if (string.IsNullOrEmpty(reqId))
        {
            return;
        }

        bool ok = root["ok"]?.GetValue<bool>() ?? false;
        if (_pendingRestoreAcks.TryRemove(reqId, out TaskCompletionSource<bool>? tcs))
        {
            tcs.TrySetResult(ok);
        }
    }

    private async Task<CapturedBrowserSession?> CaptureFromConnectionAsync(
        ClientConnection conn,
        int timeoutMs,
        CancellationToken cancellationToken)
    {
        string browser = conn.Browser;
        string reqId = $"cap-{Interlocked.Increment(ref _nextReqId)}";
        var tcs = new TaskCompletionSource<CapturedBrowserSession>(TaskCreationOptions.RunContinuationsAsynchronously);
        _pendingCaptures[reqId] = tcs;

        try
        {
            byte[] payload = JsonSerializer.SerializeToUtf8Bytes(new { type = "capture", reqId }, WireJsonOptions);
            await conn.SendFrameAsync(payload, BrowserBridge.MaxOutgoingFrameBytes, cancellationToken).ConfigureAwait(false);

            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            Task delayTask = Task.Delay(timeoutMs, timeoutCts.Token);
            Task completed = await Task.WhenAny(tcs.Task, delayTask).ConfigureAwait(false);
            if (ReferenceEquals(completed, tcs.Task))
            {
                timeoutCts.Cancel();
                return await tcs.Task.ConfigureAwait(false);
            }
        }
        catch
        {
            // Fall through to cached session fallback.
        }
        finally
        {
            _pendingCaptures.TryRemove(reqId, out _);
        }

        return !string.IsNullOrEmpty(browser) && _cachedSessions.TryGetValue(browser, out CapturedBrowserSession? cached)
            ? cached
            : null;
    }

    private async Task<int> PushWindowsToConnectionAsync(
        ClientConnection conn,
        IReadOnlyList<CapturedBrowserWindow> windows,
        CancellationToken cancellationToken)
    {
        int restored = 0;

        for (int i = 0; i < windows.Count; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            string reqId = $"rst-{Interlocked.Increment(ref _nextReqId)}";
            var ackTcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            _pendingRestoreAcks[reqId] = ackTcs;

            try
            {
                byte[] payload = JsonSerializer.SerializeToUtf8Bytes(
                    new
                    {
                        type = "restore_window",
                        reqId,
                        closeStarterNewTabs = i == 0,
                        window = windows[i]
                    },
                    WireJsonOptions);

                await conn.SendFrameAsync(payload, BrowserBridge.MaxOutgoingFrameBytes, cancellationToken)
                    .ConfigureAwait(false);

                using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                Task delayTask = Task.Delay(10_000, timeoutCts.Token);
                Task completed = await Task.WhenAny(ackTcs.Task, delayTask).ConfigureAwait(false);
                if (ReferenceEquals(completed, ackTcs.Task))
                {
                    timeoutCts.Cancel();
                    if (await ackTcs.Task.ConfigureAwait(false))
                    {
                        restored++;
                    }
                }
            }
            catch
            {
                // Skip failed window frame without blocking remaining windows.
            }
            finally
            {
                _pendingRestoreAcks.TryRemove(reqId, out _);
            }
        }

        return restored;
    }

    private static bool TryLaunchBrowser(string browser)
    {
        string exeName = browser.ToLowerInvariant() switch
        {
            "edge" => "msedge.exe",
            "brave" => "brave.exe",
            "vivaldi" => "vivaldi.exe",
            "opera" => "opera.exe",
            _ => "chrome.exe"
        };

        try
        {
            using Process? p = Process.Start(new ProcessStartInfo(exeName) { UseShellExecute = true });
            return p is not null;
        }
        catch
        {
            string[] candidatePaths = browser.ToLowerInvariant() switch
            {
                "edge" =>
                [
                    Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Microsoft", "Edge", "Application", "msedge.exe"),
                    Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Microsoft", "Edge", "Application", "msedge.exe")
                ],
                "brave" =>
                [
                    Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "BraveSoftware", "Brave-Browser", "Application", "brave.exe"),
                    Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "BraveSoftware", "Brave-Browser", "Application", "brave.exe"),
                    Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "BraveSoftware", "Brave-Browser", "Application", "brave.exe")
                ],
                "vivaldi" =>
                [
                    Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Vivaldi", "Application", "vivaldi.exe"),
                    Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Vivaldi", "Application", "vivaldi.exe")
                ],
                "opera" =>
                [
                    Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "Opera", "opera.exe"),
                    Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Opera", "opera.exe")
                ],
                _ =>
                [
                    Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Google", "Chrome", "Application", "chrome.exe"),
                    Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Google", "Chrome", "Application", "chrome.exe"),
                    Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Google", "Chrome", "Application", "chrome.exe")
                ]
            };

            foreach (string path in candidatePaths)
            {
                if (!File.Exists(path))
                {
                    continue;
                }

                try
                {
                    using Process? p = Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
                    return p is not null;
                }
                catch
                {
                    continue;
                }
            }

            return false;
        }
    }

    private static bool IsBrowserProcessRunning(string browser)
    {
        string processName = browser.ToLowerInvariant() switch
        {
            "edge" => "msedge",
            "brave" => "brave",
            "vivaldi" => "vivaldi",
            "opera" => "opera",
            _ => "chrome"
        };

        Process[] processes = Process.GetProcessesByName(processName);
        try
        {
            return processes.Length > 0;
        }
        finally
        {
            foreach (Process proc in processes)
            {
                proc.Dispose();
            }
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _cts.Cancel();

        foreach (ClientConnection conn in _connections.Values)
        {
            conn.Dispose();
        }

        _connections.Clear();
        _activeByBrowser.Clear();
        _cts.Dispose();
    }

    private sealed class ClientConnection : IDisposable
    {
        private readonly SemaphoreSlim _writeLock = new(1, 1);

        public ClientConnection(long connectionId, NamedPipeServerStream pipe)
        {
            ConnectionId = connectionId;
            Pipe = pipe;
        }

        public long ConnectionId { get; }
        public NamedPipeServerStream Pipe { get; }
        public string Browser { get; set; } = string.Empty;
        public bool IsConnected => Pipe.IsConnected;

        public async Task SendFrameAsync(byte[] payload, int maxBytes, CancellationToken cancellationToken)
        {
            await _writeLock.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                await BrowserBridge.WriteFrameAsync(Pipe, payload, maxBytes, cancellationToken).ConfigureAwait(false);
            }
            finally
            {
                _writeLock.Release();
            }
        }

        public void Dispose()
        {
            _writeLock.Dispose();
            Pipe.Dispose();
        }
    }

    private sealed record PendingBrowserRestore(
        CapturedBrowserSession Session,
        DateTimeOffset ExpiresAtUtc,
        TaskCompletionSource<int> Completion,
        string? TimestampLabel = null,
        bool UseTabGroup = false);
}
