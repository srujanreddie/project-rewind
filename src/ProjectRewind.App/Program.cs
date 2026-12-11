namespace ProjectRewind.App;

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        // Phase 2 Native Messaging relay hook: intercept Chrome/Edge extension launches
        // BEFORE DPI initialization, SingleInstance mutex, or tray creation.
        if (IsNativeMessagingInvocation(args))
        {
            return;
        }

        NativeMethods.SetProcessDpiAwarenessContext(NativeMethods.DpiAwarenessContextPerMonitorAwareV2);
        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);

        using var singleInstance = new Mutex(true, @"Local\ProjectRewind.SingleInstance", out bool createdNew);
        if (!createdNew)
        {
            return;
        }

        NativeMethods.SetProcessShutdownParameters(0x3FF, 0);
        using var trayContext = new TrayAppContext();
        Application.Run(trayContext);
    }

    internal static bool IsNativeMessagingInvocation(string[] args)
        => args.Any(a =>
            a.StartsWith("chrome-extension://", StringComparison.OrdinalIgnoreCase) ||
            a.StartsWith("extension://", StringComparison.OrdinalIgnoreCase));
}
