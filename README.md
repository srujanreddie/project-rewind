# Project Rewind

A lightweight Windows 11 desktop & system-tray session manager (`.NET 10`, `net10.0-windows`) that automatically remembers your open desktop apps (including active files/workspaces), File Explorer folders, and browser tabs/scroll positions, lets you organize named workspaces, and restores them on demand or after login.

## Features

- **Interactive Desktop Window + System Tray (`MainForm` + `NotifyIcon`):** Launches into a full taskbar/Alt+Tab window with live session inspection, selective checkbox restore, named workspace management, auto-save interval settings, and optional **Minimize to Tray on Close**.
- **Configurable Auto-Save (`settings.json`):** Polls open windows, Explorer folders, and connected browsers every **10 seconds** by default (`10s` / `20s` / `30s` / `1m` / `5m` or paused), writing only to the automatic recovery slot (`snapshot.json`) without overwriting your named workspaces.
- **Named Workspaces (`workspaces\`):** Save, rename, restore, and delete named workspaces (e.g., `Work`, `Study`, `Coding`), stored DPAPI-encrypted under `%LOCALAPPDATA%\ProjectRewind\workspaces\`.
- **Open-File & Workspace Resolution (`InAppStateResolver`):** Automatically resolves open documents from window titles and Windows `Recent` shortcuts (Word, Excel, PowerPoint, PDFs, Notepad, Notepad++), VS Code / Cursor / Windsurf / VSCodium / Antigravity workspaces from `storage.json`, and VLC media files + playback timestamps (`--start-time`).
- **Pre-Restart Session Protection:** Preserves your pre-restart snapshot (`pending-restore.json`) on startup so background saves after login don't overwrite what you had open before rebooting.
- **Fast Shutdown Save:** Listens for Windows shutdown/logoff (`WM_QUERYENDSESSION` / `WM_ENDSESSION`) and saves your session in `<300ms`.
- **Encrypted Local Storage:** Saves `%LOCALAPPDATA%\ProjectRewind\snapshot.json` and workspaces encrypted with Windows DPAPI (`CurrentUser` scope) using atomic file replacement.
- **Monitor-Aware Restore:** Relaunches apps and File Explorer folders, avoids duplicating already-open folders/apps, and clamps window bounds onto active monitor work areas if displays were disconnected or rearranged.
- **Multi-Browser Session Restore:**
  - **Chrome / Edge / Brave / Vivaldi / Opera:** Captures and restores non-incognito browser window bounds/states, tabs, pinned state, and per-tab scroll positions (`scrollX`/`scrollY`) over Windows Native Messaging via `ProjectRewind.Extension`. Without the extension loaded, Chromium browsers automatically fall back to `--restore-last-session`.
  - **Firefox:** Automatically reads `recovery.jsonlz4` (`mozLz40`) from active Firefox profiles to reopen windows and tabs without needing an extension.

## Requirements

- Windows 10 / Windows 11 (x64)
- [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) (for building/running from source) or the .NET 10 Windows Desktop Runtime (for published releases)

## Browser Extension Setup (Chrome, Edge, Brave, Vivaldi, Opera)

The Manifest V3 extension in `ProjectRewind.Extension/` consists of two plain files (`manifest.json` and `background.js`) with no build step:

1. Start `ProjectRewind.App` first. On startup, it automatically registers the Native Messaging host (`com.projectrewind.host`) at `%LOCALAPPDATA%\ProjectRewind\com.projectrewind.host.json` and under `HKCU\Software\...\NativeMessagingHosts\com.projectrewind.host` for Chrome, Edge, Brave, and Vivaldi.
2. Open `chrome://extensions` (or `edge://extensions` / `brave://extensions` / `vivaldi://extensions`).
3. Enable **Developer mode**.
4. Click **Load unpacked** and select the `ProjectRewind.Extension` folder (or click **Setup Browser Extension...** in the tray menu to copy the path automatically).

## Run & Test

```powershell
# Run the tray app
dotnet run --project src/ProjectRewind.App

# Run unit tests
dotnet test
```

### Local Verification (Desktop + Browser)

1. Run `ProjectRewind.App` and verify the tray icon appears and the extension connects cleanly.
2. Open a desktop app (e.g., Notepad), a local File Explorer folder, and a Chrome or Edge window with multiple tabs (pin a tab and scroll down on a web page).
3. Right-click the tray icon and click **Save Snapshot Now** (confirm the balloon summary reports saved apps/folders and browser windows).
4. Close the apps, File Explorer folder, and browser window (or close specific tabs), then click **Restore Last Session**.
5. Verify desktop windows and File Explorer snap back to their monitor bounds and Chrome/Edge restores the window, tabs, pinned state, and scroll offsets cleanly.

## Roadmap

- **Phase 3 (Advanced Windows Support):** Multi-process UWP (`ApplicationFrameHost`) activation via `IApplicationActivationManager`, named workspace profiles, Virtual Desktop tracking, and optional elevated-app placement support.
