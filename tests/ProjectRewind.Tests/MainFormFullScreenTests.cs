using System.Drawing;
using System.Windows.Forms;
using ProjectRewind.App;
using Xunit;

namespace ProjectRewind.Tests;

public sealed class MainFormFullScreenTests
{
    [Fact]
    public void NormalWindow_EntersBorderlessFullScreen_AndRestoresOriginalBounds()
    {
        using var form = new Form
        {
            StartPosition = FormStartPosition.Manual,
            FormBorderStyle = FormBorderStyle.Sizable,
            WindowState = FormWindowState.Normal,
            Bounds = new Rectangle(120, 90, 1280, 820)
        };
        var monitorBounds = new Rectangle(0, 0, 1920, 1080);
        MainForm.FullScreenRestoreState? savedState = null;

        bool entered = MainForm.ApplyFullScreen(form, enable: true, ref savedState, monitorBounds);
        Assert.True(entered);
        Assert.NotNull(savedState);
        Assert.Equal(FormBorderStyle.None, form.FormBorderStyle);
        Assert.Equal(FormWindowState.Normal, form.WindowState);
        Assert.Equal(monitorBounds, form.Bounds);

        // Calling enable=true again while already fullscreen must not overwrite saved restore state.
        bool stillEntered = MainForm.ApplyFullScreen(form, enable: true, ref savedState, new Rectangle(0, 0, 800, 600));
        Assert.True(stillEntered);
        Assert.Equal(new Rectangle(120, 90, 1280, 820), savedState!.Bounds);

        bool exited = MainForm.ApplyFullScreen(form, enable: false, ref savedState, monitorBounds);
        Assert.False(exited);
        Assert.Null(savedState);
        Assert.Equal(FormBorderStyle.Sizable, form.FormBorderStyle);
        Assert.Equal(FormWindowState.Normal, form.WindowState);
        Assert.Equal(new Rectangle(120, 90, 1280, 820), form.Bounds);
    }

    [Fact]
    public void MaximizedWindow_EntersFullScreen_AndRestoresMaximizedState()
    {
        using var form = new Form
        {
            StartPosition = FormStartPosition.Manual,
            FormBorderStyle = FormBorderStyle.Sizable,
            Bounds = new Rectangle(100, 80, 1200, 760),
            WindowState = FormWindowState.Maximized
        };
        var monitorBounds = new Rectangle(0, 0, 1920, 1080);
        MainForm.FullScreenRestoreState? savedState = null;

        bool entered = MainForm.ApplyFullScreen(form, enable: true, ref savedState, monitorBounds);
        Assert.True(entered);
        Assert.Equal(FormBorderStyle.None, form.FormBorderStyle);
        Assert.Equal(monitorBounds, form.Bounds);

        bool exited = MainForm.ApplyFullScreen(form, enable: false, ref savedState, monitorBounds);
        Assert.False(exited);
        Assert.Null(savedState);
        Assert.Equal(FormBorderStyle.Sizable, form.FormBorderStyle);
        Assert.Equal(FormWindowState.Maximized, form.WindowState);
    }

    [Fact]
    public void ExitingWhenNotFullScreen_IsNoOp()
    {
        using var form = new Form
        {
            StartPosition = FormStartPosition.Manual,
            FormBorderStyle = FormBorderStyle.Sizable,
            Bounds = new Rectangle(50, 60, 1024, 700)
        };
        MainForm.FullScreenRestoreState? savedState = null;

        bool exited = MainForm.ApplyFullScreen(form, enable: false, ref savedState);
        Assert.False(exited);
        Assert.Null(savedState);
        Assert.Equal(FormBorderStyle.Sizable, form.FormBorderStyle);
        Assert.Equal(new Rectangle(50, 60, 1024, 700), form.Bounds);
    }
}
