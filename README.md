<div align="center">
  <img src="assets/logo.png" alt="Project Rewind Logo" width="108" height="108" />
  <h1>Project Rewind</h1>
  <p><strong>A lightweight, DPAPI-encrypted Windows 10/11 session manager for desktop apps, File Explorer, and browsers.</strong></p>

  <p>
    <img src="https://img.shields.io/badge/Platform-Windows%2010%2F11%20x64-000000?style=flat-square&logo=windows" alt="Platform" />
    <img src="https://img.shields.io/badge/.NET-10.0%20WinForms-111111?style=flat-square&logo=dotnet" alt=".NET 10" />
    <img src="https://img.shields.io/badge/Browser-Chrome%20%26%20Edge%20MV3-222222?style=flat-square&logo=googlechrome" alt="Browser Extension" />
    <img src="https://img.shields.io/badge/Tests-45%20Passing-2ea44f?style=flat-square" alt="Tests Passing" />
    <img src="https://img.shields.io/badge/License-MIT-444444?style=flat-square" alt="License MIT" />
  </p>
</div>

---

## Overview

**Project Rewind** captures your active Windows desktop workspace—running Win32 & Store/UWP apps, File Explorer folders, and Chrome/Edge/Firefox sessions—and restores them cleanly to their exact monitor bounds after a reboot, crash, or workspace switch.

Built with **zero external NuGet dependencies** in the main desktop app (`net10.0-windows`), direct Win32/COM interop, and **Windows DPAPI (`CurrentUser`)** encryption for all saved session files.

## Key Features

- **Interactive Desktop UI + System Tray** — Full WinForms workspace manager (`MainForm`) with selective item checkboxes, live preview refresh, named workspaces, and optional minimize-to-tray behavior.
- **Optional Auto-Save & Rolling 30-Snapshot History** — Toggleable auto-save (`10s`, `20s`, `30s`, `1m`, `5m`) backed by `%LOCALAPPDATA%\ProjectRewind\autosaves\` (retains up to 30 recent snapshots while keeping manual Named Workspaces indefinitely).
- **Pre-Restart & `<300ms` Shutdown Protection** — Uses a hidden top-level `NativeWindow` listening to `WM_QUERYENDSESSION` / `WM_ENDSESSION` (`SetProcessShutdownParameters(0x3FF, 0)`) to persist your latest layout before Windows closes apps.
- **Encrypted Storage (`DPAPI`)** — Atomically writes `snapshot.json`, `pending-restore.json`, autosaves, and named workspaces using Win32 `CryptProtectData` / `CryptUnprotectData` (`CurrentUser` scope).
- **Multi-Monitor & DPI-Aware Placement** — Per-Monitor V2 DPI aware (`DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2`); converts `WINDOWPLACEMENT` workspace coordinates and clamps disconnected-monitor bounds safely onto active work areas.
- **UWP / Store Apps & In-App State Recovery** — Resolves `ApplicationFrameHost.exe` child AUMIDs (`IApplicationActivationManager`), Windows 11 `WindowsApps` aliases, VS Code/Cursor/Windsurf/Antigravity workspaces (`storage.json`), VLC timestamps, and Windows Recent Items (`.lnk` via `IShellLinkW`).
- **Chrome, Edge & Firefox Browser Support** —
  - **Chrome & Edge (MV3 Extension):** Captures/restores window bounds (in Chromium DIP space via `chrome.system.display`), tabs, pinned state, and per-tab `scrollX`/`scrollY` over a `CurrentUserOnly` Named Pipe Native Messaging bridge.
  - **Firefox:** Reads `recovery.jsonlz4` (`mozLz40`) session tabs automatically.

## Architecture

```mermaid
flowchart LR
    UI["MainForm + TrayAppContext"] --> WC["WindowCapture (Win32 + UWP + PEB)"]
    UI --> EC["ExplorerCapture (STA IShellWindows)"]
    UI --> BB["BrowserBridgeServer (NamedPipe)"]
    WC --> IAR["InAppStateResolver (VS Code / Recent / VLC)"]
    BB <-->|"stdio <-> NamedPipe"| MV3["ProjectRewind.Extension (MV3)"]
    UI --> SS["SnapshotStore (DPAPI + Atomic Replace)"]
    UI --> SR["SessionRestorer (Monitor Clamp + IApplicationActivationManager)"]
```

## Project Structure

```text
ProjectRewind.slnx
├── src/ProjectRewind.App/           # Desktop app (zero NuGet packages, net10.0-windows)
│   ├── Program.cs                   # Native Messaging hook, DPI init, single-instance mutex
│   ├── MainForm.cs                  # Interactive UI, workspaces, preview checkboxes, settings
│   ├── TrayAppContext.cs            # Tray icon, timer, shutdown window, restore orchestration
│   ├── WindowCapture.cs             # EnumWindows, DWMWA_CLOAKED, PEB cmdline, UWP child AUMID
│   ├── ExplorerCapture.cs           # Persistent STA COM IShellWindows reader
│   ├── InAppStateResolver.cs        # VS Code storage.json, VLC MRL, Recent .lnk resolution
│   ├── BrowserBridge.cs             # Native Messaging stdio relay + CurrentUserOnly Named Pipe
│   ├── FirefoxSessionReader.cs      # Native mozLz40 decompressor for Firefox sessions
│   ├── SessionRestorer.cs           # Parallel restore, monitor clamping, SetWindowPlacement
│   ├── SnapshotStore.cs             # DPAPI encryption, canonical hash dedup, 30-history pruning
│   ├── SettingsStore.cs             # Atomic settings persistence (%LOCALAPPDATA%\ProjectRewind)
│   ├── NativeMethods.cs             # Explicit P/Invoke & COM interop declarations
│   ├── Models.cs                    # Immutable snapshot, workspace, and bridge records
│   └── app.ico                      # Multi-size monochrome icon (16/32/48/256)
├── ProjectRewind.Extension/         # Zero-build Chrome/Edge MV3 extension
│   ├── manifest.json
│   └── background.js
└── tests/ProjectRewind.Tests/       # xUnit test suite (45 tests)
```

## Quick Start

### Option 1 — Portable Release (End Users, No `.NET` Install Needed)
1. Download `ProjectRewind-win-x64.zip` from [Releases](../../releases).
2. Extract the archive to a permanent folder and run `ProjectRewind.App.exe`.
3. *(Optional)* Click **Setup Browser Extension...** in the app and load `ProjectRewind.Extension/` as an unpacked extension in `chrome://extensions` or `edge://extensions`.

### Option 2 — Build & Test from Source (Developers)

**Prerequisites:** Windows 10/11 (x64) and [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0).

```powershell
# Clone and run unit tests
git clone https://github.com/srujanreddie/project-rewind.git
cd project-rewind
dotnet test tests/ProjectRewind.Tests/ProjectRewind.Tests.csproj -c Release

# Run the desktop app
dotnet run --project src/ProjectRewind.App/ProjectRewind.App.csproj -c Release

# Publish a self-contained single-file executable
dotnet publish src/ProjectRewind.App/ProjectRewind.App.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o publish/portable
```

## Known Windows OS Boundaries

- **Private In-Memory App State:** External tools cannot snapshot private RAM inside arbitrary apps (unsaved Notepad drawings/text, Discord active channel, Spotify playback state). Built-in app session restore or Windows Hibernate (`shutdown /h`) covers full RAM state.
- **Elevated (Admin) Windows:** Running as a standard Medium-integrity user process respects Windows UIPI; command lines and repositioning of High-integrity admin windows are skipped gracefully without failing capture or restore.
- **Virtual Desktops:** Captures the active virtual desktop (`DWMWA_CLOAKED` filters off-desktop windows) without relying on undocumented `ImmersiveShell` COM internals.

## License

Released under the [MIT License](LICENSE).
