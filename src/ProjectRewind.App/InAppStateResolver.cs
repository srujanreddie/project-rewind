using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace ProjectRewind.App;

internal sealed record RecentEntry(string TargetPath, DateTime LastWriteTimeUtc);

internal static partial class InAppStateResolver
{
    private static readonly HashSet<string> BrowserProcessNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "chrome.exe",
        "msedge.exe",
        "brave.exe",
        "vivaldi.exe",
        "opera.exe",
        "arc.exe",
        "firefox.exe",
        "librewolf.exe",
        "waterfox.exe",
        "zen.exe"
    };

    private static readonly Dictionary<string, string> VsCodeDataFolderByExe = new(StringComparer.OrdinalIgnoreCase)
    {
        ["code.exe"] = "Code",
        ["code - insiders.exe"] = "Code - Insiders",
        ["cursor.exe"] = "Cursor",
        ["windsurf.exe"] = "Windsurf",
        ["vscodium.exe"] = "VSCodium",
        ["antigravity.exe"] = "Antigravity"
    };

    private static readonly HashSet<string> NonDocumentExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".exe", ".msi", ".bat", ".cmd", ".ps1", ".lnk", ".url", ".dll", ".sys", ".com", ".scr"
    };

    private static readonly string[] AppTitleSuffixes =
    [
        " - Visual Studio Code",
        " - Visual Studio Code - Insiders",
        " - Cursor",
        " - Windsurf",
        " - VSCodium",
        " - Antigravity",
        " - VLC media player",
        " - Adobe Acrobat Reader (64-bit)",
        " - Adobe Acrobat Reader (32-bit)",
        " - Adobe Acrobat Reader",
        " - Adobe Acrobat Pro",
        " - Adobe Acrobat",
        " - Foxit PDF Reader",
        " - SumatraPDF",
        " - Notepad++",
        " - Notepad",
        " - Microsoft Word",
        " - Word",
        " - Microsoft Excel",
        " - Excel",
        " - Microsoft PowerPoint",
        " - PowerPoint",
        " - WordPad",
        " - Sublime Text",
        " - Paint",
        " - Photos",
        " - Obsidian",
        " - Typora"
    ];

    private static readonly HashSet<string> GenericBlankTitles = new(StringComparer.OrdinalIgnoreCase)
    {
        "untitled", "untitled.txt", "document", "document1", "book1", "presentation1",
        "new tab", "home", "welcome", "get started", "settings", "vlc media player",
        "visual studio code", "cursor", "windsurf", "notepad", "paint", "photos"
    };

    [GeneratedRegex(@"(?:[A-Za-z]:\\|\\\\)[^\r\n<>""|?*]+", RegexOptions.CultureInvariant)]
    private static partial Regex WindowsPathRegex();

    internal static bool IsAnyBrowserExecutable(string? executablePathOrName)
    {
        if (string.IsNullOrWhiteSpace(executablePathOrName))
        {
            return false;
        }

        return BrowserProcessNames.Contains(Path.GetFileName(executablePathOrName));
    }

    internal static bool HasExplicitPathOrUrlArgument(
        string? args,
        Func<string, bool>? fileExists = null,
        Func<string, bool>? dirExists = null)
    {
        if (string.IsNullOrWhiteSpace(args))
        {
            return false;
        }

        fileExists ??= File.Exists;
        dirExists ??= Directory.Exists;

        foreach (string rawToken in SplitCommandTokens(args))
        {
            string token = rawToken.Trim('"');
            if (string.IsNullOrWhiteSpace(token))
            {
                continue;
            }

            if (token.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
                token.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ||
                token.StartsWith("file://", StringComparison.OrdinalIgnoreCase) ||
                token.StartsWith(@"\\", StringComparison.Ordinal) ||
                (token.Length >= 3 && char.IsLetter(token[0]) && token[1] == ':' && (token[2] == '\\' || token[2] == '/')))
            {
                return true;
            }

            if (!token.StartsWith('-') && !token.StartsWith('/') &&
                (fileExists(token) || dirExists(token)))
            {
                return true;
            }
        }

        return false;
    }

    internal static string? ResolveMissingArguments(
        string exePath,
        string? windowTitle,
        string? existingArgs,
        Func<string, bool>? fileExists = null,
        Func<string, bool>? dirExists = null,
        IReadOnlyList<RecentEntry>? recentEntries = null,
        string? appDataDir = null)
    {
        fileExists ??= File.Exists;
        dirExists ??= Directory.Exists;

        if (HasExplicitPathOrUrlArgument(existingArgs, fileExists, dirExists))
        {
            return existingArgs;
        }

        if (string.IsNullOrWhiteSpace(exePath) ||
            string.IsNullOrWhiteSpace(windowTitle) ||
            IsAnyBrowserExecutable(exePath))
        {
            return existingArgs;
        }

        string? resolved = TryExtractPathFromTitle(windowTitle, fileExists, dirExists);
        if (!string.IsNullOrWhiteSpace(resolved))
        {
            return CombineArguments(existingArgs, QuoteArgument(resolved));
        }

        string exeName = Path.GetFileName(exePath);
        appDataDir ??= Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);

        if (VsCodeDataFolderByExe.TryGetValue(exeName, out string? editorDataFolder))
        {
            string? workspacePath = TryResolveVsCodeWorkspace(
                windowTitle,
                editorDataFolder,
                appDataDir,
                fileExists,
                dirExists);
            if (!string.IsNullOrWhiteSpace(workspacePath))
            {
                return CombineArguments(existingArgs, QuoteArgument(workspacePath));
            }
        }

        if (string.Equals(exeName, "vlc.exe", StringComparison.OrdinalIgnoreCase))
        {
            string? vlcArgs = TryResolveVlcArguments(windowTitle, appDataDir, fileExists);
            if (!string.IsNullOrWhiteSpace(vlcArgs))
            {
                return CombineArguments(existingArgs, vlcArgs);
            }
        }

        recentEntries ??= Array.Empty<RecentEntry>();
        string? recentMatch = TryMatchRecentDocument(windowTitle, exeName, recentEntries, fileExists);
        if (!string.IsNullOrWhiteSpace(recentMatch))
        {
            return CombineArguments(existingArgs, QuoteArgument(recentMatch));
        }

        return existingArgs;
    }

    internal static string? TryExtractPathFromTitle(
        string windowTitle,
        Func<string, bool>? fileExists = null,
        Func<string, bool>? dirExists = null)
    {
        fileExists ??= File.Exists;
        dirExists ??= Directory.Exists;

        foreach (Match match in WindowsPathRegex().Matches(windowTitle))
        {
            string raw = match.Value.Trim();
            foreach (string candidate in EnumerateTrimmedPathCandidates(raw))
            {
                if (fileExists(candidate) || dirExists(candidate))
                {
                    return candidate;
                }
            }
        }

        return null;
    }

    internal static string? TryResolveVsCodeWorkspace(
        string windowTitle,
        string editorDataFolder,
        string? appDataDir,
        Func<string, bool>? fileExists = null,
        Func<string, bool>? dirExists = null)
    {
        if (string.IsNullOrWhiteSpace(appDataDir))
        {
            return null;
        }

        string storagePath = Path.Combine(appDataDir, editorDataFolder, "User", "globalStorage", "storage.json");
        if (!File.Exists(storagePath))
        {
            return null;
        }

        fileExists ??= File.Exists;
        dirExists ??= Directory.Exists;

        try
        {
            using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(storagePath));
            var openedCandidates = new List<string>();
            var backupAndRecentCandidates = new List<string>();

            if (doc.RootElement.TryGetProperty("windowsState", out JsonElement windowsState) &&
                windowsState.ValueKind == JsonValueKind.Object)
            {
                if (windowsState.TryGetProperty("openedWindows", out JsonElement opened) &&
                    opened.ValueKind == JsonValueKind.Array)
                {
                    foreach (JsonElement win in opened.EnumerateArray())
                    {
                        AddVsCodeWindowCandidate(win, openedCandidates);
                    }
                }

                if (windowsState.TryGetProperty("lastActiveWindow", out JsonElement lastWin) &&
                    lastWin.ValueKind == JsonValueKind.Object)
                {
                    AddVsCodeWindowCandidate(lastWin, openedCandidates);
                }
            }

            if (doc.RootElement.TryGetProperty("backupWorkspaces", out JsonElement backup) &&
                backup.ValueKind == JsonValueKind.Object &&
                backup.TryGetProperty("folders", out JsonElement backupFolders) &&
                backupFolders.ValueKind == JsonValueKind.Array)
            {
                foreach (JsonElement item in backupFolders.EnumerateArray())
                {
                    if (item.ValueKind == JsonValueKind.Object &&
                        item.TryGetProperty("folderUri", out JsonElement uriEl) &&
                        uriEl.ValueKind == JsonValueKind.String &&
                        TryDecodeFileUri(uriEl.GetString(), out string localPath))
                    {
                        backupAndRecentCandidates.Add(localPath);
                    }
                }
            }

            if (doc.RootElement.TryGetProperty("profileAssociations", out JsonElement profileAssoc) &&
                profileAssoc.ValueKind == JsonValueKind.Object &&
                profileAssoc.TryGetProperty("workspaces", out JsonElement workspacesObj) &&
                workspacesObj.ValueKind == JsonValueKind.Object)
            {
                foreach (JsonProperty prop in workspacesObj.EnumerateObject())
                {
                    if (TryDecodeFileUri(prop.Name, out string localPath))
                    {
                        backupAndRecentCandidates.Add(localPath);
                    }
                }
            }

            IReadOnlyList<string> titleParts = ExtractVsCodeTitleSegments(windowTitle);
            if (titleParts.Count == 0)
            {
                return null;
            }

            string? matchedOpened = MatchWorkspaceByName(openedCandidates, titleParts, fileExists, dirExists);
            if (!string.IsNullOrWhiteSpace(matchedOpened))
            {
                return matchedOpened;
            }

            string? matchedRecent = MatchWorkspaceByName(backupAndRecentCandidates, titleParts, fileExists, dirExists);
            if (!string.IsNullOrWhiteSpace(matchedRecent))
            {
                return matchedRecent;
            }

            // If only one folder was open and the title isn't a Welcome screen, reuse it safely.
            List<string> validOpened = openedCandidates
                .Where(p => dirExists(p) || fileExists(p))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            if (validOpened.Count == 1 && !titleParts.Any(p => GenericBlankTitles.Contains(p)))
            {
                return validOpened[0];
            }
        }
        catch
        {
            // Ignore malformed or locked storage.json cleanly.
        }

        return null;
    }

    internal static string? TryResolveVlcArguments(
        string windowTitle,
        string? appDataDir,
        Func<string, bool>? fileExists = null)
    {
        if (string.IsNullOrWhiteSpace(appDataDir))
        {
            return null;
        }

        string iniPath = Path.Combine(appDataDir, "vlc", "vlc-qt-interface.ini");
        if (!File.Exists(iniPath))
        {
            return null;
        }

        fileExists ??= File.Exists;

        try
        {
            string[] lines = File.ReadAllLines(iniPath);
            bool inRecents = false;
            string? rawList = null;
            string? rawTimes = null;

            foreach (string rawLine in lines)
            {
                string line = rawLine.Trim();
                if (line.StartsWith('[') && line.EndsWith(']'))
                {
                    inRecents = string.Equals(line, "[RecentsMRL]", StringComparison.OrdinalIgnoreCase);
                    continue;
                }

                if (!inRecents)
                {
                    continue;
                }

                if (line.StartsWith("list=", StringComparison.OrdinalIgnoreCase))
                {
                    rawList = line["list=".Length..];
                }
                else if (line.StartsWith("times=", StringComparison.OrdinalIgnoreCase))
                {
                    rawTimes = line["times=".Length..];
                }
            }

            if (string.IsNullOrWhiteSpace(rawList))
            {
                return null;
            }

            List<string> mrlEntries = SplitQtIniList(rawList);
            List<string> timeEntries = string.IsNullOrWhiteSpace(rawTimes) ? [] : SplitQtIniList(rawTimes);
            IReadOnlyList<string> titleCandidates = ExtractDocumentTitleCandidates(windowTitle, "vlc.exe");
            if (titleCandidates.Count == 0)
            {
                return null;
            }

            for (int i = 0; i < mrlEntries.Count; i++)
            {
                if (!TryDecodeFileUri(mrlEntries[i], out string localPath) || !fileExists(localPath))
                {
                    continue;
                }

                string fileName = Path.GetFileName(localPath);
                string stem = Path.GetFileNameWithoutExtension(localPath);
                if (!titleCandidates.Any(c =>
                    string.Equals(c, fileName, StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(c, stem, StringComparison.OrdinalIgnoreCase)))
                {
                    continue;
                }

                if (i < timeEntries.Count &&
                    long.TryParse(timeEntries[i].Trim(), out long ms) &&
                    ms >= 5000)
                {
                    long seconds = ms / 1000;
                    return $"{QuoteArgument(localPath)} --start-time={seconds}";
                }

                return QuoteArgument(localPath);
            }
        }
        catch
        {
            // Ignore unreadable VLC INI files cleanly.
        }

        return null;
    }

    internal static string? TryMatchRecentDocument(
        string windowTitle,
        string exeName,
        IReadOnlyList<RecentEntry> recentEntries,
        Func<string, bool>? fileExists = null)
    {
        if (recentEntries.Count == 0)
        {
            return null;
        }

        fileExists ??= File.Exists;
        IReadOnlyList<string> candidates = ExtractDocumentTitleCandidates(windowTitle, exeName);
        if (candidates.Count == 0)
        {
            return null;
        }

        // First pass: exact filename match (e.g., "notes.txt")
        foreach (string titleCandidate in candidates)
        {
            foreach (RecentEntry entry in recentEntries)
            {
                if (!IsPlausibleDocumentTarget(entry.TargetPath, fileExists))
                {
                    continue;
                }

                if (string.Equals(Path.GetFileName(entry.TargetPath), titleCandidate, StringComparison.OrdinalIgnoreCase))
                {
                    return entry.TargetPath;
                }
            }
        }

        // Second pass: filename stem match (e.g., "Quarterly Report" -> "Quarterly Report.docx")
        foreach (string titleCandidate in candidates)
        {
            foreach (RecentEntry entry in recentEntries)
            {
                if (!IsPlausibleDocumentTarget(entry.TargetPath, fileExists))
                {
                    continue;
                }

                string stem = Path.GetFileNameWithoutExtension(entry.TargetPath);
                if (!string.IsNullOrWhiteSpace(stem) &&
                    string.Equals(stem, titleCandidate, StringComparison.OrdinalIgnoreCase))
                {
                    return entry.TargetPath;
                }
            }
        }

        return null;
    }

    private static readonly object RecentCacheLock = new();
    private static IReadOnlyList<RecentEntry> _cachedRecentEntries = Array.Empty<RecentEntry>();

    internal static IReadOnlyList<RecentEntry> LoadRecentEntries(int maxFiles = 100, bool allowDiskScan = true)
    {
        if (!allowDiskScan)
        {
            lock (RecentCacheLock)
            {
                return _cachedRecentEntries;
            }
        }

        string recentDir = Environment.GetFolderPath(Environment.SpecialFolder.Recent);
        if (string.IsNullOrWhiteSpace(recentDir) || !Directory.Exists(recentDir))
        {
            return Array.Empty<RecentEntry>();
        }

        var results = new List<RecentEntry>();
        try
        {
            IEnumerable<FileInfo> links = new DirectoryInfo(recentDir)
                .EnumerateFiles("*.lnk", SearchOption.TopDirectoryOnly)
                .OrderByDescending(f => f.LastWriteTimeUtc)
                .Take(maxFiles);

            foreach (FileInfo lnk in links)
            {
                string? target = TryResolveShortcutTarget(lnk.FullName);
                if (!string.IsNullOrWhiteSpace(target))
                {
                    results.Add(new RecentEntry(target, lnk.LastWriteTimeUtc));
                }
            }
        }
        catch
        {
            // Keep capture resilient if Recent folder access fails.
        }

        lock (RecentCacheLock)
        {
            _cachedRecentEntries = results;
        }

        return results;
    }

    internal static string? TryResolveShortcutTarget(string lnkPath)
    {
        object? shellLinkObj = null;
        try
        {
            Type? shellLinkType = Type.GetTypeFromCLSID(NativeMethods.ClsidShellLink);
            if (shellLinkType is null)
            {
                return null;
            }

            shellLinkObj = Activator.CreateInstance(shellLinkType);
            if (shellLinkObj is not System.Runtime.InteropServices.ComTypes.IPersistFile persistFile ||
                shellLinkObj is not NativeMethods.IShellLinkW shellLink)
            {
                return null;
            }

            persistFile.Load(lnkPath, (int)NativeMethods.StgmRead);

            const int maxChars = 1024;
            nint buffer = Marshal.AllocHGlobal(maxChars * sizeof(char));
            try
            {
                int hr = shellLink.GetPath(buffer, maxChars, 0, 0);
                if (hr != 0)
                {
                    hr = shellLink.GetPath(buffer, maxChars, 0, NativeMethods.SlgpRawPath);
                }

                if (hr != 0)
                {
                    return null;
                }

                string path = (Marshal.PtrToStringUni(buffer) ?? string.Empty).Trim();
                return string.IsNullOrWhiteSpace(path) ? null : path;
            }
            finally
            {
                Marshal.FreeHGlobal(buffer);
            }
        }
        catch
        {
            return null;
        }
        finally
        {
            if (shellLinkObj is not null && Marshal.IsComObject(shellLinkObj))
            {
                Marshal.FinalReleaseComObject(shellLinkObj);
            }
        }
    }

    private static bool IsPlausibleDocumentTarget(string targetPath, Func<string, bool> fileExists)
    {
        if (string.IsNullOrWhiteSpace(targetPath))
        {
            return false;
        }

        string ext = Path.GetExtension(targetPath);
        if (NonDocumentExtensions.Contains(ext))
        {
            return false;
        }

        return fileExists(targetPath);
    }

    private static IReadOnlyList<string> ExtractDocumentTitleCandidates(string windowTitle, string exeName)
    {
        string cleaned = CleanWindowTitlePrefixAndTags(windowTitle);
        if (string.IsNullOrWhiteSpace(cleaned))
        {
            return Array.Empty<string>();
        }

        foreach (string suffix in AppTitleSuffixes)
        {
            if (cleaned.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
            {
                cleaned = cleaned[..^suffix.Length].Trim();
                break;
            }
        }

        cleaned = CleanWindowTitlePrefixAndTags(cleaned);
        var candidates = new List<string>();

        void AddCandidate(string value)
        {
            string trimmed = CleanWindowTitlePrefixAndTags(value);
            if (trimmed.Length >= 2 &&
                !GenericBlankTitles.Contains(trimmed) &&
                !candidates.Contains(trimmed, StringComparer.OrdinalIgnoreCase))
            {
                candidates.Add(trimmed);
            }
        }

        AddCandidate(cleaned);

        // Also handle generic "DocName - AppName" or "DocName — AppName"
        string exeStem = Path.GetFileNameWithoutExtension(exeName);
        int lastDash = cleaned.LastIndexOf(" - ", StringComparison.Ordinal);
        if (lastDash > 0)
        {
            string right = cleaned[(lastDash + 3)..].Trim();
            string left = cleaned[..lastDash].Trim();
            if (!string.IsNullOrWhiteSpace(left) &&
                (right.Contains(exeStem, StringComparison.OrdinalIgnoreCase) || lastDash > 0))
            {
                AddCandidate(left);
            }
        }

        int lastEmDash = cleaned.LastIndexOf(" — ", StringComparison.Ordinal);
        if (lastEmDash > 0)
        {
            AddCandidate(cleaned[..lastEmDash]);
        }

        return candidates;
    }

    private static string CleanWindowTitlePrefixAndTags(string title)
    {
        string s = title.Trim();
        while (s.Length > 0 && (s[0] == '*' || s[0] == '●' || s[0] == '•'))
        {
            s = s[1..].TrimStart();
        }

        foreach (string tag in new[] { " [Compatibility Mode]", " [Read-Only]", " (Read-Only)", " - Saved to this PC", " - Saved" })
        {
            if (s.EndsWith(tag, StringComparison.OrdinalIgnoreCase))
            {
                s = s[..^tag.Length].TrimEnd();
            }
        }

        return s;
    }

    private static IReadOnlyList<string> ExtractVsCodeTitleSegments(string windowTitle)
    {
        string cleaned = CleanWindowTitlePrefixAndTags(windowTitle);
        foreach (string tag in new[] { " [Administrator]", " (Workspace)" })
        {
            cleaned = cleaned.Replace(tag, string.Empty, StringComparison.OrdinalIgnoreCase).Trim();
        }

        foreach (string suffix in AppTitleSuffixes)
        {
            if (cleaned.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
            {
                cleaned = cleaned[..^suffix.Length].Trim();
                break;
            }
        }

        if (string.IsNullOrWhiteSpace(cleaned))
        {
            return Array.Empty<string>();
        }

        var parts = new List<string> { cleaned };
        foreach (string seg in cleaned.Split(" - ", StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (!parts.Contains(seg, StringComparer.OrdinalIgnoreCase))
            {
                parts.Add(seg);
            }
        }

        return parts;
    }

    private static void AddVsCodeWindowCandidate(JsonElement win, List<string> targets)
    {
        if (win.TryGetProperty("folder", out JsonElement folderEl) &&
            folderEl.ValueKind == JsonValueKind.String &&
            TryDecodeFileUri(folderEl.GetString(), out string folderPath))
        {
            targets.Add(folderPath);
        }

        if (win.TryGetProperty("workspaceIdentifier", out JsonElement wsId) &&
            wsId.ValueKind == JsonValueKind.Object &&
            wsId.TryGetProperty("configPath", out JsonElement cfgEl) &&
            cfgEl.ValueKind == JsonValueKind.String &&
            TryDecodeFileUri(cfgEl.GetString(), out string wsPath))
        {
            targets.Add(wsPath);
        }
    }

    private static string? MatchWorkspaceByName(
        IEnumerable<string> workspacePaths,
        IReadOnlyList<string> titleParts,
        Func<string, bool> fileExists,
        Func<string, bool> dirExists)
    {
        foreach (string candidate in workspacePaths)
        {
            if (string.IsNullOrWhiteSpace(candidate))
            {
                continue;
            }

            if (!dirExists(candidate) && !fileExists(candidate))
            {
                continue;
            }

            string folderName = Path.GetFileName(candidate.TrimEnd('\\', '/'));
            string stem = Path.GetFileNameWithoutExtension(candidate);
            if (titleParts.Any(p =>
                string.Equals(p, folderName, StringComparison.OrdinalIgnoreCase) ||
                (!string.IsNullOrWhiteSpace(stem) && string.Equals(p, stem, StringComparison.OrdinalIgnoreCase))))
            {
                return candidate;
            }
        }

        return null;
    }

    private static bool TryDecodeFileUri(string? raw, out string localPath)
    {
        localPath = string.Empty;
        if (string.IsNullOrWhiteSpace(raw))
        {
            return false;
        }

        string trimmed = raw.Trim();
        if (trimmed.StartsWith("file://", StringComparison.OrdinalIgnoreCase))
        {
            if (Uri.TryCreate(trimmed, UriKind.Absolute, out Uri? uri) && uri.IsFile)
            {
                localPath = uri.LocalPath;
                return !string.IsNullOrWhiteSpace(localPath);
            }

            return false;
        }

        if ((trimmed.Length >= 3 && char.IsLetter(trimmed[0]) && trimmed[1] == ':') ||
            trimmed.StartsWith(@"\\", StringComparison.Ordinal))
        {
            localPath = trimmed;
            return true;
        }

        return false;
    }

    private static IEnumerable<string> EnumerateTrimmedPathCandidates(string raw)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        string current = raw.Trim().TrimEnd('*', ' ', '\t');
        if (seen.Add(current))
        {
            yield return current;
        }

        while (true)
        {
            int idx = current.LastIndexOf(" - ", StringComparison.Ordinal);
            int emIdx = current.LastIndexOf(" — ", StringComparison.Ordinal);
            int pipeIdx = current.LastIndexOf(" | ", StringComparison.Ordinal);
            int splitIdx = Math.Max(idx, Math.Max(emIdx, pipeIdx));
            if (splitIdx <= 2)
            {
                break;
            }

            current = current[..splitIdx].TrimEnd('*', ' ', '\t');
            if (seen.Add(current))
            {
                yield return current;
            }
        }
    }

    private static List<string> SplitQtIniList(string raw)
    {
        var items = new List<string>();
        bool inQuotes = false;
        int start = 0;

        for (int i = 0; i < raw.Length; i++)
        {
            char c = raw[i];
            if (c == '"')
            {
                inQuotes = !inQuotes;
            }
            else if (c == ',' && !inQuotes)
            {
                items.Add(raw[start..i].Trim().Trim('"'));
                start = i + 1;
            }
        }

        if (start <= raw.Length)
        {
            items.Add(raw[start..].Trim().Trim('"'));
        }

        return items;
    }

    private static IEnumerable<string> SplitCommandTokens(string args)
    {
        int i = 0;
        int len = args.Length;
        while (i < len)
        {
            while (i < len && char.IsWhiteSpace(args[i]))
            {
                i++;
            }

            if (i >= len)
            {
                break;
            }

            int start = i;
            bool inQuotes = false;
            while (i < len)
            {
                if (args[i] == '"')
                {
                    inQuotes = !inQuotes;
                }
                else if (!inQuotes && char.IsWhiteSpace(args[i]))
                {
                    break;
                }

                i++;
            }

            yield return args[start..i];
        }
    }

    private static string QuoteArgument(string path) => $"\"{path}\"";

    private static string CombineArguments(string? existingArgs, string extraArgs)
        => string.IsNullOrWhiteSpace(existingArgs)
            ? extraArgs
            : $"{existingArgs.Trim()} {extraArgs}";
}
