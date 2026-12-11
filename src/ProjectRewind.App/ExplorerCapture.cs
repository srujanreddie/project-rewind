using System.Reflection;
using System.Runtime.InteropServices;

namespace ProjectRewind.App;

internal sealed class ExplorerCapture : IDisposable
{
    private static readonly Guid ShellWindowsClsid = new("9BA05972-F6A8-11CF-A442-00A0C90A8F39");

    private readonly Thread _staThread;
    private readonly AutoResetEvent _workSignal = new(false);
    private readonly object _stateLock = new();

    private ManualResetEventSlim? _pendingDone;
    private IReadOnlyList<CapturedExplorerWindow> _cached = Array.Empty<CapturedExplorerWindow>();
    private int _isBusy;
    private volatile bool _disposed;

    public ExplorerCapture()
    {
        _staThread = new Thread(StaWorkerLoop)
        {
            IsBackground = true,
            Name = "ProjectRewind.ExplorerSTA"
        };
        _staThread.SetApartmentState(ApartmentState.STA);
        _staThread.Start();
    }

    internal static string? TryParseFileUriToPath(string? locationUrl)
    {
        if (string.IsNullOrWhiteSpace(locationUrl))
        {
            return null;
        }

        if (!Uri.TryCreate(locationUrl, UriKind.Absolute, out Uri? uri) || !uri.IsFile)
        {
            return null;
        }

        string localPath = uri.LocalPath;
        return string.IsNullOrWhiteSpace(localPath) ? null : localPath;
    }

    internal IReadOnlyList<CapturedExplorerWindow> GetCachedSnapshot()
    {
        lock (_stateLock)
        {
            return _cached;
        }
    }

    public IReadOnlyList<CapturedExplorerWindow> CaptureExplorerWindows(int timeoutMs = 1500)
    {
        if (_disposed || timeoutMs <= 0)
        {
            return GetCachedSnapshot();
        }

        if (Interlocked.CompareExchange(ref _isBusy, 1, 0) != 0)
        {
            return GetCachedSnapshot();
        }

        var done = new ManualResetEventSlim(false);
        lock (_stateLock)
        {
            _pendingDone = done;
        }

        _workSignal.Set();

        try
        {
            _ = done.Wait(timeoutMs);
            return GetCachedSnapshot();
        }
        finally
        {
            lock (_stateLock)
            {
                if (ReferenceEquals(_pendingDone, done))
                {
                    _pendingDone = null;
                }
            }

            done.Dispose();
        }
    }

    private void StaWorkerLoop()
    {
        while (!_disposed)
        {
            _workSignal.WaitOne();
            if (_disposed)
            {
                break;
            }

            try
            {
                var captured = CaptureOnStaThread();
                lock (_stateLock)
                {
                    _cached = captured;
                }
            }
            catch
            {
                // Keep cached explorer windows if Shell COM temporarily fails.
            }
            finally
            {
                ManualResetEventSlim? done;
                lock (_stateLock)
                {
                    done = _pendingDone;
                }

                Interlocked.Exchange(ref _isBusy, 0);
                try
                {
                    done?.Set();
                }
                catch (ObjectDisposedException)
                {
                    // Caller timed out and already disposed the wait handle.
                }
            }
        }
    }

    private static List<CapturedExplorerWindow> CaptureOnStaThread()
    {
        var results = new List<CapturedExplorerWindow>();
        var seenHwnds = new HashSet<nint>();

        Type? swType = Type.GetTypeFromCLSID(ShellWindowsClsid);
        if (swType is null)
        {
            return results;
        }

        object? shellWindows = null;
        try
        {
            shellWindows = Activator.CreateInstance(swType);
            if (shellWindows is null)
            {
                return results;
            }

            object? countObj = swType.InvokeMember("Count", BindingFlags.GetProperty, null, shellWindows, null);
            int count = Convert.ToInt32(countObj);

            for (int i = 0; i < count; i++)
            {
                object? item = null;
                try
                {
                    item = swType.InvokeMember("Item", BindingFlags.InvokeMethod, null, shellWindows, [i]);
                    if (item is null)
                    {
                        continue;
                    }

                    Type itemType = item.GetType();
                    string? fullName = itemType.InvokeMember("FullName", BindingFlags.GetProperty, null, item, null) as string;
                    if (!string.Equals(Path.GetFileName(fullName), "explorer.exe", StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    object? hwndObj = itemType.InvokeMember("HWND", BindingFlags.GetProperty, null, item, null);
                    nint hwnd = hwndObj is null ? 0 : (nint)Convert.ToInt64(hwndObj);
                    if (hwnd == 0 || !seenHwnds.Add(hwnd))
                    {
                        continue;
                    }

                    if (!NativeMethods.IsWindowVisible(hwnd) || WindowCapture.IsWindowCloaked(hwnd))
                    {
                        continue;
                    }

                    string? locationUrl = itemType.InvokeMember("LocationURL", BindingFlags.GetProperty, null, item, null) as string;
                    string? localPath = TryParseFileUriToPath(locationUrl);
                    if (string.IsNullOrWhiteSpace(localPath) || !Directory.Exists(localPath))
                    {
                        continue;
                    }

                    if (!WindowCapture.TryGetWindowPlacementBounds(hwnd, out BoundsRect normalBounds, out int showCmd))
                    {
                        continue;
                    }

                    results.Add(new CapturedExplorerWindow(localPath, normalBounds, showCmd)
                    {
                        Hwnd = hwnd
                    });
                }
                catch (Exception ex) when (ex is COMException or TargetInvocationException or UnauthorizedAccessException or InvalidCastException)
                {
                    // Skip individual closing/virtual Explorer shell items without dropping healthy windows.
                }
                finally
                {
                    ReleaseComObject(item);
                }
            }
        }
        catch (Exception ex) when (ex is COMException or TargetInvocationException or UnauthorizedAccessException)
        {
            // Shell COM unavailable (e.g., explorer restarting); caller receives last cached state.
        }
        finally
        {
            ReleaseComObject(shellWindows);
        }

        return results;
    }

    private static void ReleaseComObject(object? comObj)
    {
        if (comObj is not null && Marshal.IsComObject(comObj))
        {
            Marshal.FinalReleaseComObject(comObj);
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _workSignal.Set();
        _staThread.Join(200);
        _workSignal.Dispose();
    }
}
