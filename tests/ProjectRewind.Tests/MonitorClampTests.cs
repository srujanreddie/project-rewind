using ProjectRewind.App;
using Xunit;

namespace ProjectRewind.Tests;

public sealed class MonitorClampTests
{
    private static readonly MonitorWorkArea Primary1080p = new(
        MonitorBounds: new BoundsRect(0, 0, 1920, 1080),
        WorkArea: new BoundsRect(0, 0, 1920, 1040),
        IsPrimary: true);

    [Fact]
    public void DisconnectedSecondMonitorBounds_ClampIntoPrimaryWorkArea()
    {
        var saved = new BoundsRect(3000, 200, 800, 600);

        (BoundsRect clamped, MonitorWorkArea target) = SessionRestorer.ComputeMonitorClamp(saved, [Primary1080p]);

        Assert.Equal(Primary1080p, target);
        Assert.Equal(new BoundsRect(1120, 200, 800, 600), clamped);
    }

    [Fact]
    public void OversizedWindow_ClampsToWorkAreaDimensions()
    {
        var oversized = new BoundsRect(100, 100, 2500, 1600);

        (BoundsRect clamped, _) = SessionRestorer.ComputeMonitorClamp(oversized, [Primary1080p]);

        Assert.Equal(new BoundsRect(0, 0, 1920, 1040), clamped);
    }

    [Fact]
    public void LeftAndTopTaskbarWorkAreaOffset_RoundTripsBetweenWorkspaceAndScreenCoordinates()
    {
        var offsetMonitor = new MonitorWorkArea(
            MonitorBounds: new BoundsRect(0, 0, 1920, 1080),
            WorkArea: new BoundsRect(80, 40, 1840, 1040),
            IsPrimary: true);

        var rcMonitor = new NativeMethods.RECT { Left = 0, Top = 0, Right = 1920, Bottom = 1080 };
        var rcWork = new NativeMethods.RECT { Left = 80, Top = 40, Right = 1920, Bottom = 1080 };
        var workspaceNormal = new NativeMethods.RECT { Left = 100, Top = 50, Right = 900, Bottom = 650 };

        BoundsRect screenBounds = WindowCapture.WorkspaceToScreenBounds(workspaceNormal, rcMonitor, rcWork);
        Assert.Equal(new BoundsRect(180, 90, 800, 600), screenBounds);

        NativeMethods.RECT roundTrippedWorkspace = WindowCapture.ScreenToWorkspaceRect(screenBounds, offsetMonitor);
        Assert.Equal(workspaceNormal.Left, roundTrippedWorkspace.Left);
        Assert.Equal(workspaceNormal.Top, roundTrippedWorkspace.Top);
        Assert.Equal(workspaceNormal.Right, roundTrippedWorkspace.Right);
        Assert.Equal(workspaceNormal.Bottom, roundTrippedWorkspace.Bottom);

        NativeMethods.WINDOWPLACEMENT wp = SessionRestorer.BuildWindowPlacement(
            screenBounds,
            NativeMethods.SwShowMaximized,
            [offsetMonitor]);
        Assert.Equal((uint)NativeMethods.SwShowMaximized, wp.showCmd);
        Assert.Equal(workspaceNormal.Left, wp.rcNormalPosition.Left);
        Assert.Equal(workspaceNormal.Top, wp.rcNormalPosition.Top);
        Assert.Equal(workspaceNormal.Right, wp.rcNormalPosition.Right);
        Assert.Equal(workspaceNormal.Bottom, wp.rcNormalPosition.Bottom);
    }

    [Fact]
    public void NegativeCoordinateLeftMonitor_PreservesWindowBoundsOnLeftMonitor()
    {
        var leftMonitor = new MonitorWorkArea(
            MonitorBounds: new BoundsRect(-1920, 0, 1920, 1080),
            WorkArea: new BoundsRect(-1920, 0, 1920, 1040),
            IsPrimary: false);

        var saved = new BoundsRect(-1500, 100, 800, 600);

        (BoundsRect clamped, MonitorWorkArea target) = SessionRestorer.ComputeMonitorClamp(saved, [leftMonitor, Primary1080p]);

        Assert.Equal(leftMonitor, target);
        Assert.Equal(saved, clamped);
    }
}
