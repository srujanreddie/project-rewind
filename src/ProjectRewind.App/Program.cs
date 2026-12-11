namespace ProjectRewind.App;

internal static class Program
{
    internal const string ActivateEventName = @"Local\ProjectRewind.ActivateMainWindow";

    [STAThread]
    private static void Main(string[] args)
    {
        if (IsNativeMessagingInvocation(args))
        {
            BrowserBridge.RunNativeMessagingRelay();
            return;
        }

        NativeMethods.SetProcessDpiAwarenessContext(NativeMethods.DpiAwarenessContextPerMonitorAwareV2);
        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        Application.ThreadException += (_, e) => LogUnhandledException("UI", e.Exception);
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            if (e.ExceptionObject is Exception ex)
            {
                LogUnhandledException("AppDomain", ex);
            }
        };

        using var singleInstance = new Mutex(true, @"Local\ProjectRewind.SingleInstance", out bool createdNew);
        if (!createdNew)
        {
            TrySignalExistingInstance();
            return;
        }

        NativeMethods.SetProcessShutdownParameters(0x3FF, 0);
        using var trayContext = new TrayAppContext();
        Application.Run(trayContext);
    }

    private static void TrySignalExistingInstance()
    {
        try
        {
            if (EventWaitHandle.TryOpenExisting(ActivateEventName, out EventWaitHandle? activateEvent))
            {
                using (activateEvent)
                {
                    activateEvent.Set();
                }

                return;
            }
        }
        catch
        {
            // Fall through to user notice if older instance cannot be signaled.
        }

        MessageBox.Show(
            "An earlier instance of Project Rewind is already running in the system tray (near the clock).\n\nRight-click its tray icon and click Exit, then launch this version again.",
            "Project Rewind",
            MessageBoxButtons.OK,
            MessageBoxIcon.Information);
    }

    internal static bool IsNativeMessagingInvocation(string[] args)
        => args.Any(a =>
            a.StartsWith("chrome-extension://", StringComparison.OrdinalIgnoreCase) ||
            a.StartsWith("extension://", StringComparison.OrdinalIgnoreCase));

    private static void LogUnhandledException(string source, Exception ex)
    {
        try
        {
            string dir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "ProjectRewind");
            Directory.CreateDirectory(dir);
            string logPath = Path.Combine(dir, "error.log");
            File.AppendAllText(logPath, $"[{DateTimeOffset.Now:O}] [{source}] {ex}{Environment.NewLine}");
        }
        catch
        {
            // Never throw from crash logger.
        }
    }
}
