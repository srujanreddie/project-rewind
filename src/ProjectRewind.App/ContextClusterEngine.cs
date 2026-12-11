namespace ProjectRewind.App;

internal static class ContextClusterEngine
{
    internal const long CoOccurrenceWindowMs = 90_000;
    internal const long ReturnMergeWindowMs = 600_000;

    private static readonly HashSet<string> BrowserProcessNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "chrome.exe",
        "msedge.exe",
        "brave.exe",
        "vivaldi.exe",
        "opera.exe",
        "firefox.exe",
        "arc.exe",
        "browser"
    };

    internal static bool IsBrowserApp(string? appName)
        => !string.IsNullOrWhiteSpace(appName) && BrowserProcessNames.Contains(Path.GetFileName(appName.Trim()));

    internal static (string ClusterKey, string Label, string PrimaryApp, string? DominantDomain, bool IsBrowserOnly) ClassifySnapshot(
        string activeAppName,
        string activeWindowTitle,
        string? activeDocPath,
        IReadOnlyList<RecallTabEntry> tabs)
    {
        string normalizedApp = string.IsNullOrWhiteSpace(activeAppName)
            ? "unknown"
            : Path.GetFileName(activeAppName.Trim());

        string? dominantDomain = tabs.FirstOrDefault(t => t.IsActive)?.Domain
            ?? tabs.FirstOrDefault()?.Domain;
        if (string.IsNullOrWhiteSpace(dominantDomain))
        {
            dominantDomain = null;
        }

        if (IsBrowserApp(normalizedApp))
        {
            string domainPart = dominantDomain ?? "web-browsing";
            return (
                $"web:{domainPart.ToLowerInvariant()}",
                $"Browser: {domainPart}",
                normalizedApp,
                dominantDomain,
                IsBrowserOnly: true);
        }

        string appDisplay = FormatFriendlyAppName(normalizedApp);
        string projectToken = ExtractProjectOrDocumentToken(activeWindowTitle, activeDocPath);
        string key = $"app:{normalizedApp.ToLowerInvariant()}|{projectToken.ToLowerInvariant()}";
        string label = string.IsNullOrWhiteSpace(projectToken) || string.Equals(projectToken, appDisplay, StringComparison.OrdinalIgnoreCase)
            ? appDisplay
            : $"{appDisplay}: {projectToken}";

        return (key, label, normalizedApp, dominantDomain, IsBrowserOnly: false);
    }

    internal static string FormatFriendlyAppName(string exeFileName)
    {
        string baseName = Path.GetFileNameWithoutExtension(exeFileName);
        if (string.Equals(baseName, "Code", StringComparison.OrdinalIgnoreCase))
        {
            return "VS Code";
        }

        if (string.Equals(baseName, "devenv", StringComparison.OrdinalIgnoreCase))
        {
            return "Visual Studio";
        }

        if (string.Equals(baseName, "WindowsTerminal", StringComparison.OrdinalIgnoreCase))
        {
            return "Terminal";
        }

        if (string.Equals(baseName, "explorer", StringComparison.OrdinalIgnoreCase))
        {
            return "Explorer";
        }

        return baseName.Length > 0 ? baseName : exeFileName;
    }

    internal static string ExtractProjectOrDocumentToken(string? windowTitle, string? docPath)
    {
        if (!string.IsNullOrWhiteSpace(docPath))
        {
            string cleanPath = docPath.Trim().Trim('"');
            string leaf = Path.GetFileName(cleanPath.TrimEnd('\\', '/'));
            if (!string.IsNullOrWhiteSpace(leaf))
            {
                return leaf;
            }
        }

        if (string.IsNullOrWhiteSpace(windowTitle))
        {
            return string.Empty;
        }

        string[] parts = windowTitle.Split([" - ", " — ", " | "], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length >= 3)
        {
            // e.g. "Program.cs - ProjectRewind - Visual Studio Code" -> "ProjectRewind"
            return parts[^2];
        }

        return parts.Length > 0 ? parts[0] : windowTitle.Trim();
    }
}
