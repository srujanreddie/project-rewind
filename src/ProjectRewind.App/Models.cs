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
    int ShowCmd)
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
        ShowCmd == other.ShowCmd;

    public override int GetHashCode() =>
        HashCode.Combine(ExecutablePath, Arguments, CommandLineUnavailable, Aumid, NormalBounds, ShowCmd);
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

internal sealed record SessionSnapshot(
    DateTimeOffset CapturedAtUtc,
    IReadOnlyList<CapturedWindow> Windows,
    IReadOnlyList<CapturedExplorerWindow> ExplorerWindows);

internal sealed record SnapshotEnvelope(
    int Version,
    bool Encrypted,
    string Protection,
    DateTimeOffset CapturedAtUtc,
    string Payload);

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
    string? WorkingDirectory);

internal sealed record RestoreSummary(
    bool SnapshotFound,
    int AppsRestored,
    int ExplorerRestored,
    int AlreadyRunningSkipped,
    int MissingOrFailedSkipped,
    int RepositionSkippedOrElevated,
    string? ErrorMessage = null);
