using System.Text.Json.Serialization;

namespace ProjectRewind.App;

internal sealed record BoundsRect(int Left, int Top, int Width, int Height)
{
    [JsonIgnore]
    public int Right => Left + Width;

    [JsonIgnore]
    public int Bottom => Top + Height;

    [JsonIgnore]
    public bool IsValidSize => Width > 0 && Height > 0;
}

internal sealed record MonitorWorkArea(BoundsRect MonitorBounds, BoundsRect WorkArea, bool IsPrimary);

internal sealed record CapturedWindow(
    string ExecutablePath,
    string? Arguments,
    bool CommandLineUnavailable,
    string? Aumid,
    BoundsRect NormalBounds,
    int ShowCmd,
    string? WindowTitle = null)
{
    [JsonIgnore]
    public nint Hwnd { get; init; }

    public bool Equals(CapturedWindow? other) =>
        other is not null &&
        string.Equals(ExecutablePath, other.ExecutablePath, StringComparison.Ordinal) &&
        string.Equals(Arguments, other.Arguments, StringComparison.Ordinal) &&
        CommandLineUnavailable == other.CommandLineUnavailable &&
        string.Equals(Aumid, other.Aumid, StringComparison.Ordinal) &&
        EqualityComparer<BoundsRect>.Default.Equals(NormalBounds, other.NormalBounds) &&
        ShowCmd == other.ShowCmd &&
        string.Equals(WindowTitle, other.WindowTitle, StringComparison.Ordinal);

    public override int GetHashCode() =>
        HashCode.Combine(ExecutablePath, Arguments, CommandLineUnavailable, Aumid, NormalBounds, ShowCmd, WindowTitle);
}

internal sealed record CapturedExplorerWindow(
    string FolderPath,
    BoundsRect NormalBounds,
    int ShowCmd)
{
    [JsonIgnore]
    public nint Hwnd { get; init; }

    public bool Equals(CapturedExplorerWindow? other) =>
        other is not null &&
        string.Equals(FolderPath, other.FolderPath, StringComparison.Ordinal) &&
        EqualityComparer<BoundsRect>.Default.Equals(NormalBounds, other.NormalBounds) &&
        ShowCmd == other.ShowCmd;

    public override int GetHashCode() =>
        HashCode.Combine(FolderPath, NormalBounds, ShowCmd);
}

internal sealed record CapturedBrowserTab(
    int Index,
    string Url,
    bool Active,
    bool Pinned,
    int ScrollX,
    int ScrollY);

internal sealed record CapturedBrowserWindow(
    int Left,
    int Top,
    int Width,
    int Height,
    string State,
    IReadOnlyList<CapturedBrowserTab> Tabs)
{
    public bool Equals(CapturedBrowserWindow? other) =>
        other is not null &&
        Left == other.Left &&
        Top == other.Top &&
        Width == other.Width &&
        Height == other.Height &&
        string.Equals(State, other.State, StringComparison.Ordinal) &&
        Tabs.SequenceEqual(other.Tabs);

    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(Left);
        hash.Add(Top);
        hash.Add(Width);
        hash.Add(Height);
        hash.Add(State, StringComparer.Ordinal);
        foreach (CapturedBrowserTab tab in Tabs)
        {
            hash.Add(tab);
        }

        return hash.ToHashCode();
    }
}

internal sealed record CapturedBrowserSession(
    string Browser,
    IReadOnlyList<CapturedBrowserWindow> Windows)
{
    public bool Equals(CapturedBrowserSession? other) =>
        other is not null &&
        string.Equals(Browser, other.Browser, StringComparison.Ordinal) &&
        Windows.SequenceEqual(other.Windows);

    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(Browser, StringComparer.Ordinal);
        foreach (CapturedBrowserWindow window in Windows)
        {
            hash.Add(window);
        }

        return hash.ToHashCode();
    }
}

internal sealed record SessionSnapshot(
    DateTimeOffset CapturedAtUtc,
    IReadOnlyList<CapturedWindow> Windows,
    IReadOnlyList<CapturedExplorerWindow> ExplorerWindows,
    IReadOnlyList<CapturedBrowserSession>? Browsers = null);

internal sealed record SnapshotEnvelope(
    int Version,
    bool Encrypted,
    string Protection,
    DateTimeOffset CapturedAtUtc,
    string Payload);

internal sealed record AppSettings(
    bool AutoSaveEnabled = true,
    int AutoSaveIntervalSeconds = 10,
    bool MinimizeToTrayOnClose = true);

internal sealed record WorkspacePayload(
    string Name,
    SessionSnapshot Snapshot);

internal sealed record NamedWorkspace(
    string Id,
    string Name,
    SessionSnapshot Snapshot);

internal sealed record AutoSaveHistoryEntry(
    string Id,
    SessionSnapshot Snapshot);

internal sealed record WindowCandidate(
    uint ProcessId,
    uint CurrentProcessId,
    bool IsVisible,
    uint CloakedFlags,
    long ExStyle,
    bool HasOwner,
    BoundsRect WindowRect,
    string ClassName,
    string? ExecutablePath);

internal sealed record LaunchTarget(
    string FileName,
    string? Arguments,
    bool UseShellExecute,
    string? WorkingDirectory,
    string? Aumid = null,
    bool UseActivationManager = false);

internal sealed record RestoreSummary(
    bool SnapshotFound,
    int AppsRestored,
    int ExplorerRestored,
    int AlreadyRunningSkipped,
    int MissingOrFailedSkipped,
    int RepositionSkippedOrElevated,
    int BrowserWindowsRestored = 0,
    string? ErrorMessage = null);
