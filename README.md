# Project Rewind

A lightweight Windows 11 system-tray utility (`.NET 10`, `net10.0-windows`) that automatically remembers your open desktop apps, File Explorer folders, and Chrome/Edge browser sessions, then restores them to their exact monitor positions.

## Features

- **Automatic Background Capture:** Polls open application windows, File Explorer folder windows, and connected browser sessions every 20 seconds, skipping disk writes when nothing has changed.
- **Fast Shutdown Save:** Listens for Windows shutdown/logoff (`WM_QUERYENDSESSION` / `WM_ENDSESSION`) and saves your session in `<300ms`.
- **Encrypted Local Storage:** Saves `%LOCALAPPDATA%\ProjectRewind\snapshot.json` encrypted with Windows DPAPI (`CurrentUser` scope) using atomic file replacement.
- **Monitor-Aware Restore:** Relaunches apps and File Explorer folders, avoids duplicating already-open folders/apps, and clamps window bounds onto active monitor work areas if displays were disconnected or rearranged.
- **Chrome & Edge Browser Bridge (Phase 2):** Captures and restores non-incognito browser window bounds/states, tabs, pinned state, and per-tab scroll positions (`scrollX`/`scrollY`) over Windows Native Messaging without duplicating windows.
- **Minimal 5-Item Tray Menu:**
  - **Save Snapshot Now** — Captures and saves immediately with a summary balloon.
  - **Restore Last Session** — Reopens saved apps, folders, and browser windows and reports counts.
  - **Open Snapshot Folder** — Opens `%LOCALAPPDATA%\ProjectRewind` in Explorer.
  - **Start with Windows** — Toggles auto-start in `HKCU\Software\Microsoft\Windows\CurrentVersion\Run`.
  - **Exit** — Saves if needed and exits cleanly.

## Requirements

- Windows 10 / Windows 11 (x64)
- [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) (for building/running from source) or the .NET 10 Windows Desktop Runtime (for published releases)

## Browser Extension Setup (Chrome & Edge)

The Manifest V3 extension in `ProjectRewind.Extension/` consists of two plain files (`manifest.json` and `background.js`) with no build step:

1. Start `ProjectRewind.App` first. On startup, it automatically registers the Native Messaging host (`com.projectrewind.host`) at `%LOCALAPPDATA%\ProjectRewind\com.projectrewind.host.json` and under:
   - `HKCU\Software\Google\Chrome\NativeMessagingHosts\com.projectrewind.host`
   - `HKCU\Software\Microsoft\Edge\NativeMessagingHosts\com.projectrewind.host`
2. Open `chrome://extensions` (Chrome) or `edge://extensions` (Edge).
3. Enable **Developer mode**.
4. Click **Load unpacked** and select the `ProjectRewind.Extension` folder.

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
