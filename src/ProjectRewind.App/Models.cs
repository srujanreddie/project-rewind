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
    int ScrollY,
    string? Title = null);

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

internal enum RestoreLayoutPreset
{
    SavedPositions = 0,
    EditorBrowser60_40 = 1,
    Split50_50 = 2,
    FocusGrid3Pane = 3,
    ProportionalDpiScale = 4
}

internal sealed record AppSettings(
    bool AutoSaveEnabled = true,
    int AutoSaveIntervalSeconds = 10,
    bool MinimizeToTrayOnClose = true,
    int DwellDebounceSeconds = 3,
    int IdleTimeoutSeconds = 180,
    string PauseHotkey = "Ctrl+Shift+P",
    string PinHotkey = "Ctrl+Shift+M",
    int MaxStorageCapMb = 5120,
    int RetentionDays = 30,
    bool PrunePinnedMoments = false,
    RestoreLayoutPreset LayoutPreset = RestoreLayoutPreset.SavedPositions);

internal enum RecordingState
{
    Active,
    ManuallyPaused,
    AutoPaused
}

internal sealed record RecordingStatusInfo(
    RecordingState State,
    string? Reason = null,
    DateTimeOffset? ManualPauseUntilUtc = null)
{
    public string WireStatus => State switch
    {
        RecordingState.ManuallyPaused => "MANUALLY_PAUSED",
        RecordingState.AutoPaused => "AUTO_PAUSED",
        _ => "ACTIVE"
    };
}

internal static class PrivacyRuleTypes
{
    internal const string DomainRegex = "DOMAIN_REGEX";
    internal const string AppExe = "APP_EXE";
    internal const string WindowTitleRegex = "WINDOW_TITLE_REGEX";
}

internal sealed record PrivacyRule(
    long Id,
    string RuleType,
    string Pattern,
    bool IsEnabled = true);

internal sealed record ForegroundWindowSample(
    nint Hwnd,
    uint ProcessId,
    string AppName,
    string? ExePath,
    string WindowTitle,
    string? DocPath,
    string? Aumid);

internal sealed record RecallTabEntry(
    int WindowId,
    int TabIndex,
    string Url,
    string NormalizedUrl,
    string Title,
    string Domain,
    bool IsActive,
    long DwellMs = 0);

internal sealed record ClipboardSnippetRecord(
    long Id,
    long SnapshotId,
    long CapturedUtcMs,
    string Kind,
    string AppName,
    string WindowTitle,
    string Content,
    int RedactedCount = 0);

internal sealed record ClipboardFilterResult(
    bool ShouldStore,
    string Content,
    string Kind,
    int RedactedCount,
    string? BlockReason = null);

internal sealed record RecallSnapshotRecord(
    long Id,
    long TimestampUtcMs,
    string ActiveAppName,
    string ActiveWindowTitle,
    string? ActiveExePath,
    string? ActiveDocPath,
    long IdleDurationMs,
    long? ContextClusterId,
    string? ThumbnailPath,
    long DwellMs,
    IReadOnlyList<RecallTabEntry> BrowserTabs,
    IReadOnlyList<ClipboardSnippetRecord>? ClipboardSnippets = null);

internal sealed record ContextClusterSummary(
    long Id,
    string Label,
    string PrimaryApp,
    string ClusterKey,
    string? DominantDomain,
    long StartedUtcMs,
    long EndedUtcMs,
    long TotalDwellMs,
    int SnapshotCount,
    int LinkedTabCount);

internal sealed record ContextClusterDetail(
    ContextClusterSummary Summary,
    IReadOnlyList<RecallSnapshotRecord> Snapshots,
    IReadOnlyList<RecallTabEntry> UniqueTabs);

internal sealed record PinnedMomentRecord(
    long Id,
    long SnapshotId,
    long CreatedUtcMs,
    string Note,
    string? Tags,
    long SnapshotTimestampUtcMs,
    string ActiveAppName,
    string ActiveWindowTitle);

internal sealed record TimelineBucketItem(
    long SnapshotId,
    long TimestampUtcMs,
    long DwellMs,
    long IdleDurationMs,
    string ActiveAppName,
    string ActiveWindowTitle,
    string? ClusterLabel,
    bool HasPin,
    int ClipboardCount = 0);

internal sealed record TimelineDayBucket(
    DateOnly LocalDate,
    long StartUtcMs,
    long EndUtcMs,
    IReadOnlyList<TimelineBucketItem> Snapshots,
    IReadOnlyList<PinnedMomentRecord> PinnedMoments);

internal sealed record RecallSearchHit(
    long SnapshotId,
    long TimestampUtcMs,
    string ActiveAppName,
    string ActiveWindowTitle,
    string? MatchedUrl,
    string? MatchedDomain,
    string? PinnedNote,
    string Snippet,
    double Score,
    bool IsPinned);

internal sealed record DailyMetricItem(
    string Name,
    long DwellMs,
    int VisitCount,
    string? SampleUrl = null);

internal sealed record DailyRecapReport(
    DateOnly Date,
    long TotalActiveMs,
    IReadOnlyList<DailyMetricItem> TopDomains,
    IReadOnlyList<DailyMetricItem> TopApps,
    IReadOnlyList<ContextClusterSummary> Clusters,
    IReadOnlyList<DailyMetricItem> KeyPagesVisited,
    IReadOnlyList<PinnedMomentRecord> PinnedMoments);

internal enum ExportScopeKind
{
    DateRange,
    ContextCluster,
    SearchResults,
    PinnedMoments
}

internal enum ExportFormatKind
{
    Markdown,
    Json
}

internal sealed record ExportOptions(
    ExportScopeKind Scope,
    ExportFormatKind Format,
    DateOnly StartDate,
    DateOnly EndDate,
    long? ClusterId = null,
    IReadOnlyList<long>? SearchSnapshotIds = null,
    IReadOnlyList<long>? SelectedPinIds = null,
    bool IncludeRawUrls = true,
    bool IncludeDwellTimes = true,
    bool IncludeDesktopApps = true);

internal sealed record StorageMaintenanceReport(
    int ExpiredSnapshotsDeleted,
    int CapTrimmedSnapshotsDeleted,
    int OrphanClustersDeleted,
    int ThumbnailsDeleted,
    long FolderBytesBefore,
    long FolderBytesAfter);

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
