# Project Rewind

A lightweight Windows 11 system-tray utility (`.NET 10`, `net10.0-windows`) that automatically remembers your open desktop apps and File Explorer folders and restores them to their exact monitor positions.

## Features (Phase 1)

- **Automatic Background Capture:** Polls open application windows and File Explorer folder windows every 20 seconds, skipping disk writes when nothing has changed.
- **Fast Shutdown Save:** Listens for Windows shutdown/logoff (`WM_QUERYENDSESSION` / `WM_ENDSESSION`) and saves your session in `<300ms`.
- **Encrypted Local Storage:** Saves `%LOCALAPPDATA%\ProjectRewind\snapshot.json` encrypted with Windows DPAPI (`CurrentUser` scope) using atomic file replacement.
- **Monitor-Aware Restore:** Relaunches apps and File Explorer folders, avoids duplicating already-open folders/apps, and clamps window bounds onto active monitor work areas if displays were disconnected or rearranged.
- **Minimal 5-Item Tray Menu:**
  - **Save Snapshot Now** — Captures and saves immediately with a summary balloon.
  - **Restore Last Session** — Reopens saved apps and folders and reports counts.
  - **Open Snapshot Folder** — Opens `%LOCALAPPDATA%\ProjectRewind` in Explorer.
  - **Start with Windows** — Toggles auto-start in `HKCU\Software\Microsoft\Windows\CurrentVersion\Run`.
  - **Exit** — Saves if needed and exits cleanly.

## Requirements

- Windows 10 / Windows 11 (x64)
- [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) (for building/running from source) or the .NET 10 Windows Desktop Runtime (for published releases)

## Run & Test

```powershell
# Run the tray app
dotnet run --project src/ProjectRewind.App

# Run unit tests
dotnet test
```

## Roadmap

- **Phase 2 (Browser Extension):** Chrome/Edge Manifest V3 extension connected over Windows Native Messaging to save and restore browser windows, tabs, pinned state, and scroll positions without duplicating windows.
- **Phase 3 (Advanced Windows Support):** Multi-process UWP (`ApplicationFrameHost`) activation via `IApplicationActivationManager`, named workspace profiles, Virtual Desktop tracking, and optional elevated-app placement support.
