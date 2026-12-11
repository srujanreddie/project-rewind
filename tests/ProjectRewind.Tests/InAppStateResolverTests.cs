using System.Reflection;
using System.Runtime.InteropServices;
using ProjectRewind.App;
using Xunit;

namespace ProjectRewind.Tests;

public sealed class InAppStateResolverTests : IDisposable
{
    private readonly string _tempDir = Path.Combine(
        Path.GetTempPath(),
        "ProjectRewindResolverTests",
        Guid.NewGuid().ToString("N"));

    public InAppStateResolverTests()
    {
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
        {
            Directory.Delete(_tempDir, recursive: true);
        }
    }

    [Fact]
    public void ResolveMissingArguments_ExtractsDirectPathFromTitleAndRespectsExistingPaths()
    {
        string noteFile = Path.Combine(_tempDir, "my notes.txt");
        File.WriteAllText(noteFile, "hello");

        string? resolved = InAppStateResolver.ResolveMissingArguments(
            @"C:\Program Files\Notepad++\notepad++.exe",
            $"*{noteFile} - Notepad++",
            existingArgs: null);

        Assert.Equal($"\"{noteFile}\"", resolved);

        string existingArgs = $"\"{noteFile}\"";
        Assert.Equal(
            existingArgs,
            InAppStateResolver.ResolveMissingArguments(
                @"C:\Program Files\Notepad++\notepad++.exe",
                @"C:\Other\something.txt - Notepad++",
                existingArgs));

        // Browsers should never receive local document guesses from window titles.
        Assert.Null(InAppStateResolver.ResolveMissingArguments(
            @"C:\Program Files\Google\Chrome\Application\chrome.exe",
            $"*{noteFile} - Google Chrome",
            existingArgs: null));
    }

    [Fact]
    public void ResolveMissingArguments_MatchesVsCodeWorkspaceFromStorageJson()
    {
        string appData = Path.Combine(_tempDir, "AppData");
        string storageDir = Path.Combine(appData, "Code", "User", "globalStorage");
        Directory.CreateDirectory(storageDir);

        string projA = Path.Combine(_tempDir, "My Cool Project");
        string projB = Path.Combine(_tempDir, "Other Repo");
        Directory.CreateDirectory(projA);
        Directory.CreateDirectory(projB);

        string uriA = new Uri(projA).AbsoluteUri;
        string uriB = new Uri(projB).AbsoluteUri;
        File.WriteAllText(
            Path.Combine(storageDir, "storage.json"),
            $$"""
            {
              "windowsState": {
                "openedWindows": [
                  { "folder": "{{uriA}}" }
                ],
                "lastActiveWindow": { "folder": "{{uriB}}" }
              }
            }
            """);

        string? matched = InAppStateResolver.ResolveMissingArguments(
            @"C:\Users\Demo\AppData\Local\Programs\Microsoft VS Code\Code.exe",
            "● Program.cs - My Cool Project - Visual Studio Code",
            existingArgs: "--new-window",
            appDataDir: appData);

        Assert.Equal($"--new-window \"{projA}\"", matched);

        string? matchedLastActive = InAppStateResolver.ResolveMissingArguments(
            @"C:\Users\Demo\AppData\Local\Programs\Microsoft VS Code\Code.exe",
            "notes.md - Other Repo - Visual Studio Code",
            existingArgs: null,
            appDataDir: appData);

        Assert.Equal($"\"{projB}\"", matchedLastActive);

        // Welcome screen should not falsely force a random folder when multiple were open.
        string? welcome = InAppStateResolver.ResolveMissingArguments(
            @"C:\Users\Demo\AppData\Local\Programs\Microsoft VS Code\Code.exe",
            "Welcome - Visual Studio Code",
            existingArgs: null,
            appDataDir: appData);

        Assert.Null(welcome);
    }

    [Fact]
    public void ResolveMissingArguments_MatchesVlcRecentAndIncludesResumeTimestamp()
    {
        string appData = Path.Combine(_tempDir, "VlcAppData");
        string vlcDir = Path.Combine(appData, "vlc");
        Directory.CreateDirectory(vlcDir);

        string videoPath = Path.Combine(_tempDir, "lecture 04.mp4");
        File.WriteAllText(videoPath, "stub");
        string videoUri = new Uri(videoPath).AbsoluteUri;

        File.WriteAllText(
            Path.Combine(vlcDir, "vlc-qt-interface.ini"),
            $"""
            [RecentsMRL]
            list={videoUri}
            times=142500
            """);

        string? resolved = InAppStateResolver.ResolveMissingArguments(
            @"C:\Program Files\VideoLAN\VLC\vlc.exe",
            "lecture 04.mp4 - VLC media player",
            existingArgs: null,
            appDataDir: appData);

        Assert.Equal($"\"{videoPath}\" --start-time=142", resolved);
    }

    [Fact]
    public void ResolveMissingArguments_MatchesRecentDocumentsAndSkipsGenericTitlesOrExecutables()
    {
        string docPath = Path.Combine(_tempDir, "Quarterly Report.docx");
        string txtPath = Path.Combine(_tempDir, "todo.txt");
        string exePath = Path.Combine(_tempDir, "Installer.exe");
        File.WriteAllText(docPath, "doc");
        File.WriteAllText(txtPath, "txt");
        File.WriteAllText(exePath, "exe");

        RecentEntry[] recents =
        [
            new(exePath, DateTime.UtcNow),
            new(docPath, DateTime.UtcNow.AddMinutes(-1)),
            new(txtPath, DateTime.UtcNow.AddMinutes(-2))
        ];

        string? wordMatch = InAppStateResolver.ResolveMissingArguments(
            @"C:\Program Files\Microsoft Office\root\Office16\WINWORD.EXE",
            "Quarterly Report [Compatibility Mode] - Word",
            existingArgs: null,
            recentEntries: recents);

        Assert.Equal($"\"{docPath}\"", wordMatch);

        string? notepadMatch = InAppStateResolver.ResolveMissingArguments(
            @"C:\Program Files\WindowsApps\Microsoft.WindowsNotepad\Notepad.exe",
            "*todo.txt - Notepad",
            existingArgs: null,
            recentEntries: recents);

        Assert.Equal($"\"{txtPath}\"", notepadMatch);

        Assert.Null(InAppStateResolver.ResolveMissingArguments(
            @"C:\Windows\System32\notepad.exe",
            "Untitled - Notepad",
            existingArgs: null,
            recentEntries: recents));

        Assert.Null(InAppStateResolver.ResolveMissingArguments(
            @"C:\Tools\SomeApp.exe",
            "Installer - SomeApp",
            existingArgs: null,
            recentEntries: recents));
    }

    [Fact]
    public void TryResolveShortcutTarget_ResolvesRealLnkFileAndHandlesMissingFiles()
    {
        string targetFile = Path.Combine(_tempDir, "sample-target.txt");
        File.WriteAllText(targetFile, "payload");
        string lnkPath = Path.Combine(_tempDir, "sample-target.lnk");

        Type? shellType = Type.GetTypeFromProgID("WScript.Shell");
        Assert.NotNull(shellType);
        object? shellObj = Activator.CreateInstance(shellType);
        Assert.NotNull(shellObj);
        try
        {
            object? shortcut = shellType.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, shellObj, [lnkPath]);
            Assert.NotNull(shortcut);
            try
            {
                Type shortcutType = shortcut.GetType();
                shortcutType.InvokeMember("TargetPath", BindingFlags.SetProperty, null, shortcut, [targetFile]);
                shortcutType.InvokeMember("Save", BindingFlags.InvokeMethod, null, shortcut, null);
            }
            finally
            {
                if (Marshal.IsComObject(shortcut))
                {
                    Marshal.FinalReleaseComObject(shortcut);
                }
            }
        }
        finally
        {
            if (Marshal.IsComObject(shellObj))
            {
                Marshal.FinalReleaseComObject(shellObj);
            }
        }

        Assert.Equal(targetFile, InAppStateResolver.TryResolveShortcutTarget(lnkPath));
        Assert.Null(InAppStateResolver.TryResolveShortcutTarget(Path.Combine(_tempDir, "does-not-exist.lnk")));
    }
}
