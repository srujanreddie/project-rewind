using System.Drawing;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace ProjectRewind.App;

internal sealed class MainForm : Form
{
    private readonly TrayAppContext _controller;
    private readonly WebUiBridge _bridge;
    private readonly WebView2 _webView;
    private readonly System.Windows.Forms.Timer _tickTimer;
    private FullScreenRestoreState? _fullScreenRestoreState;
    private bool _webReady;
    private bool _shownMinimizeHint;

    internal sealed record FullScreenRestoreState(
        FormBorderStyle BorderStyle,
        FormWindowState WindowState,
        Rectangle Bounds);

    internal bool IsFullScreen => _fullScreenRestoreState is not null;

    public MainForm(TrayAppContext controller)
    {
        _controller = controller;
        _bridge = new WebUiBridge(controller, this);

        Text = "Project Rewind";
        Icon = _controller.AppIcon;
        StartPosition = FormStartPosition.CenterScreen;
        MinimumSize = new Size(1024, 700);
        Size = new Size(1280, 820);
        AutoScaleMode = AutoScaleMode.Dpi;
        BackColor = Color.FromArgb(10, 15, 13);
        ForeColor = Color.White;

        _webView = new WebView2
        {
            Dock = DockStyle.Fill,
            DefaultBackgroundColor = Color.FromArgb(10, 15, 13)
        };
        Controls.Add(_webView);

        _tickTimer = new System.Windows.Forms.Timer { Interval = 2000 };
        _tickTimer.Tick += (_, _) => PushStateEvent("stateUpdated");

        HandleCreated += (_, _) => TryEnableDarkTitleBar();
        Load += async (_, _) => await InitializeWebViewAsync();
        FormClosing += OnFormClosing;
        FormClosed += OnFormClosed;
    }

    internal bool ToggleFullScreen() => SetFullScreen(!IsFullScreen);

    internal bool SetFullScreen(bool enable)
    {
        if (IsDisposed)
        {
            return false;
        }

        bool wasFullScreen = IsFullScreen;
        ApplyFullScreen(this, enable, ref _fullScreenRestoreState);
        if (wasFullScreen != IsFullScreen)
        {
            // Keep the WebView2 header toggle synced when triggered via F11 / Esc / HTML5 fullscreen.
            PushStateEvent("stateUpdated");
        }

        return IsFullScreen;
    }

    internal static bool ApplyFullScreen(
        Form form,
        bool enable,
        ref FullScreenRestoreState? savedState,
        Rectangle? fullScreenBoundsOverride = null)
    {
        if (enable)
        {
            if (savedState is not null)
            {
                return true;
            }

            Rectangle restoreBounds = form.WindowState == FormWindowState.Normal
                ? form.Bounds
                : form.RestoreBounds;
            savedState = new FullScreenRestoreState(form.FormBorderStyle, form.WindowState, restoreBounds);

            Rectangle targetBounds = fullScreenBoundsOverride ?? Screen.FromControl(form).Bounds;
            form.SuspendLayout();
            try
            {
                form.WindowState = FormWindowState.Normal;
                form.FormBorderStyle = FormBorderStyle.None;
                form.Bounds = targetBounds;
            }
            finally
            {
                form.ResumeLayout(true);
            }

            return true;
        }

        if (savedState is null)
        {
            return false;
        }

        FullScreenRestoreState restore = savedState;
        savedState = null;

        form.SuspendLayout();
        try
        {
            form.WindowState = FormWindowState.Normal;
            form.FormBorderStyle = restore.BorderStyle;
            if (restore.Bounds.Width > 0 && restore.Bounds.Height > 0)
            {
                form.Bounds = restore.Bounds;
            }

            if (restore.WindowState == FormWindowState.Maximized)
            {
                form.WindowState = FormWindowState.Maximized;
            }
        }
        finally
        {
            form.ResumeLayout(true);
        }

        return false;
    }

    internal void SyncSettingsFromController()
    {
        if (IsDisposed)
        {
            return;
        }

        PushStateEvent("stateUpdated");
    }

    internal void NotifyAutoSaveCompleted()
    {
        if (IsDisposed)
        {
            return;
        }

        PushStateEvent("stateUpdated");
    }

    internal void SetActionStatus(string message)
    {
        if (IsDisposed || !_webReady || _webView.CoreWebView2 is null)
        {
            return;
        }

        _bridge.PushEvent(_webView.CoreWebView2, "statusMessage", new { message });
    }

    private void PushStateEvent(string eventName)
    {
        if (IsDisposed || !Visible || !_webReady || _webView.CoreWebView2 is null)
        {
            return;
        }

        _bridge.PushEvent(_webView.CoreWebView2, eventName, _bridge.BuildStateSnapshot());
    }

    private async Task InitializeWebViewAsync()
    {
        try
        {
            string userDataFolder = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "ProjectRewind",
                "WebView2");
            Directory.CreateDirectory(userDataFolder);

            CoreWebView2Environment env = await CoreWebView2Environment.CreateAsync(null, userDataFolder);
            await _webView.EnsureCoreWebView2Async(env);
            if (IsDisposed || _webView.CoreWebView2 is null)
            {
                return;
            }

            CoreWebView2 core = _webView.CoreWebView2;
            core.Settings.AreDefaultContextMenusEnabled = false;
            core.Settings.AreDevToolsEnabled = false;
            core.Settings.IsStatusBarEnabled = false;

            string uiDir = WebUiBridge.EnsureExtractedWebUi();
            core.SetVirtualHostNameToFolderMapping(
                WebUiBridge.VirtualHostName,
                uiDir,
                CoreWebView2HostResourceAccessKind.Allow);

            core.WebMessageReceived += async (_, args) =>
            {
                await _bridge.HandleWebMessageAsync(core, args.WebMessageAsJson);
            };

            core.NavigationCompleted += (_, _) =>
            {
                _webReady = true;
                PushStateEvent("stateUpdated");
            };

            core.ContainsFullScreenElementChanged += (_, _) =>
            {
                SetFullScreen(core.ContainsFullScreenElement);
            };

            core.Navigate($"https://{WebUiBridge.VirtualHostName}/index.html");
            _tickTimer.Start();
        }
        catch (Exception ex)
        {
            ShowFallbackRuntimeNotice(ex.Message);
        }
    }

    private void ShowFallbackRuntimeNotice(string details)
    {
        if (IsDisposed)
        {
            return;
        }

        Controls.Remove(_webView);
        var panel = new Panel
        {
            Dock = DockStyle.Fill,
            Padding = new Padding(32),
            BackColor = Color.FromArgb(10, 15, 13)
        };
        var msg = new Label
        {
            Dock = DockStyle.Fill,
            ForeColor = Color.White,
            Font = new Font("Segoe UI", 10.5f),
            Text =
                "Project Rewind requires the Microsoft Edge WebView2 Runtime to display its interface.\n\n" +
                $"Details: {details}\n\n" +
                "Background tray recording, auto-save, and Ctrl+Shift+M / Ctrl+Shift+P hotkeys continue running in the system tray."
        };
        panel.Controls.Add(msg);
        Controls.Add(panel);
    }

    private void TryEnableDarkTitleBar()
    {
        try
        {
            int useDark = 1;
            _ = NativeMethods.DwmSetWindowAttribute(Handle, 20, ref useDark, sizeof(int));
        }
        catch
        {
            // Older Windows 10 builds may not support attribute 20.
        }
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (keyData == Keys.F11)
        {
            ToggleFullScreen();
            return true;
        }

        if (keyData == Keys.Escape && IsFullScreen)
        {
            SetFullScreen(false);
            return true;
        }

        return base.ProcessCmdKey(ref msg, keyData);
    }

    private void OnFormClosing(object? sender, FormClosingEventArgs e)
    {
        if (e.CloseReason == CloseReason.UserClosing &&
            !_controller.IsExiting &&
            _controller.CurrentSettings.MinimizeToTrayOnClose)
        {
            e.Cancel = true;
            Hide();
            if (!_shownMinimizeHint)
            {
                _shownMinimizeHint = true;
                _controller.ShowTrayInfo("Project Rewind is still auto-saving in the tray. Double-click the tray icon to reopen.");
            }
        }
    }

    private void OnFormClosed(object? sender, FormClosedEventArgs e)
    {
        _tickTimer.Stop();
        _tickTimer.Dispose();
        if (!_controller.IsExiting && e.CloseReason == CloseReason.UserClosing)
        {
            _controller.ExitApplicationFromUi();
        }
    }
}
