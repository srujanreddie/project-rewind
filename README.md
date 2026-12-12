<div align="center">
  <img src="assets/logo.png" alt="Project Rewind Logo" width="108" height="108" />
  <h1>Project Rewind</h1>
  <p><strong>A local-first, privacy-shielded Windows 10/11 personal workflow recall engine &amp; session manager (.NET 10 + SQLite WAL/FTS5 + MV3).</strong></p>

  <p>
    <img src="https://img.shields.io/badge/Version-v6.0.0-00E5A0?style=flat-square" alt="Version v6.0.0" />
    <img src="https://img.shields.io/badge/Platform-Windows%2010%2F11%20x64-000000?style=flat-square&logo=windows" alt="Platform" />
    <img src="https://img.shields.io/badge/.NET-10.0%20WinForms-111111?style=flat-square&logo=dotnet" alt=".NET 10" />
    <img src="https://img.shields.io/badge/Storage-SQLite%20WAL%20%2B%20FTS5%20%2B%20DPAPI-0f766e?style=flat-square" alt="Storage" />
    <img src="https://img.shields.io/badge/Browser-Chrome%20%26%20Edge%20MV3-222222?style=flat-square&logo=googlechrome" alt="Browser Extension" />
    <img src="https://img.shields.io/badge/Tests-82%20Passing-2ea44f?style=flat-square" alt="Tests Passing" />
    <img src="https://img.shields.io/badge/License-MIT-444444?style=flat-square" alt="License MIT" />
  </p>
</div>

---

## Overview

**Project Rewind v6.0** integrates the **High-Contrast Dark & Light Emerald (`#0A0F0D` / `#00E5A0` / `#F8FAFA`)** React + Framer Motion UI directly inside **`ProjectRewind.App.exe`** via **WebView2** (`WebUiBridge.cs`), driving live Timeline scrubbing, `clip:` Clipboard Time Capsule, Adaptive Layout Snap, Search, Context Clusters, Daily Recap, Privacy Rules, and Exports.

Every window focus transition, project context, browser tab, pinned moment, recap metric, and search index stays strictly on your machine in `%LOCALAPPDATA%\ProjectRewind\` (`rewind.db` in SQLite WAL + FTS5, plus DPAPI-encrypted `CurrentUser` session files)—with zero cloud uploads or external telemetry.

## What's Included in v6.0.0

### Live Embedded WebView2 Emerald UI (New in v6.0.0)
- **WebView2 Desktop Host & JSON-RPC Bridge (`WebUiBridge.cs`)** — Embeds the compiled `saas-ui/dist/` bundle inside `ProjectRewind.App.exe` and serves it over a local virtual host (`app.projectrewind.local`) with real-time state events, DWM dark titlebar integration, and zero cloud traffic.
- **4 Live Emerald Dual-Surface Views** — **Timeline & Live** (obsidian timeline scrubber, clipboard copy-back, `#F8FAFA` workspace & auto-save switcher), **Search & Clips** (FTS5 + `clip:` filters + dark recall cards), **Clusters & Recap** (light bento analytics + animated progression curve + V-node cluster restore), and **Privacy & Settings**.
- **Borderless Full Screen Mode (`F11` / `Esc`)** — One-click header toggle and `F11` / `Esc` shortcuts expand `ProjectRewind.App.exe` to true borderless full screen while cleanly restoring normal or maximized window bounds on exit.

### Standalone UI/UX Architectures (`desktop-ui/` & `saas-ui/`)
- **Editorial Windows Desktop UI Shell (`desktop-ui/`)** — Electron + React + Tailwind v4 + Framer Motion frameless desktop shell (`1280×800`, min `1024×700`), Warm Cream/Apricot Peach/Royal Navy/Coral palette, `SkewHeading`, `FadeInStagger`, `CountUp`, `SmoothAccordion`, `ViewTransition`, `MediaDropzoneSlot`, and accessible modal/drawer overlays.
- **Emerald Dual-Surface B2B UI System (`saas-ui/`)** — React + Tailwind v4 + Framer Motion architecture featuring `#0A0F0D` obsidian gridlines & `#F8FAFA` light sections with `#00E5A0` accents, `FolderTabPanel`, 4-column `FeatureCapabilityGrid`, `FilterableCatalogGrid`, `AsymmetricEditorialGrid`, `InteractiveProcessFlowchart`, `SplitBentoMetricCard` (`AnimatedCurveSvg`), and `PlanSwitcher`.

### Secret-Safe Clipboard Time Capsule & Adaptive Layout Snap
- **Secret-Safe Clipboard & Error Snippet Time Capsule (`clip:`)** — Listens to Win32 `AddClipboardFormatListener` (`WM_CLIPBOARDUPDATE`), skips password managers (`Bitwarden.exe`, `1Password.exe`, `KeePass.exe`, `KeePassXC.exe`), Windows clipboard-exclusion markers, and Incognito/blocked windows, drops standalone tokens/keys/Luhn payment cards/banking URLs while redacting inline secrets via `PrivacyEngine`, classifies (`Error`, `Command`, `Url`, `Snippet`), indexes into SQLite `v4` (`clipboard_snippets` + `recall_fts`), supports `clip:` searches & `Clips` filtering, marks snippets on the timeline, and supports double-click copy-back.
- **Adaptive Layout Snap on Restore (`Restore Layout`)** — Enhances `SessionRestorer` (`Saved Pixels`, `60/40 Editor + Browser`, `50/50 Split`, `3-Pane Focus Grid`, `Proportional Screen Fit`) so restoring sessions or Context Clusters onto different laptop resolutions or monitor DPIs lays out editors, browsers, terminals, and folders cleanly without overlap.

### Minimal Monochrome UI & Stability
- **Strict Monochrome Dark Interface** — High-contrast `#0B0B0D` / `#141418` / `#F5F5F7` grayscale theme (`UiTheme`) across the main dashboard, timeline scrubber, pin overlay, daily recap charts, export modal, privacy rules, and storage settings, plus matching monochrome extension popup, blocklist options, badges, and grey tab groups.
- **Decluttered Toolbar (`Tools ▾`)** — Secondary actions (`Refresh Live Preview`, `Browser Extension...`, `Privacy Rules...`, `Storage & Retention...`, `Open Data Folder`) live cleanly in a `Tools ▾` dropdown menu.
- **Startup Stability Guards** — Prevents early `ListView.ItemChecked` `NullReferenceException` and small-width splitter resize races during startup.

### Search, Timeline & Pinned Moments
- **Interactive Virtualized Timeline Scrubber** — Docked at the bottom of the dark-mode UI (`24h` / `1h` / `15m` zoom via buttons or mouse wheel), loads one 24-hour bucket at a time, displays monochrome activity tracks & idle gaps, supports keyboard stepping (`Left`/`Right`, `Shift+Arrows` 15m, `Home`/`End`), Date Picker navigation, and `25 ms` playhead preview debounce.
- **Natural Language & Typo-Tolerant Search** — Pre-parses temporal/intent phrases (`"Tuesday afternoon PDF"`, `"yesterday morning GitHub repo"`, `"last 2 hours VS Code"`, `"is:pinned"`) before querying `recall_fts` with BM25 ranking and a bounded Levenshtein typo fallback (benchmarked `< 150 ms` on 50,000 rows), with one-click **Jump to Timeline** and **Restore Selected**.
- **Pinned Moments (`Ctrl+Shift+M`)** — System-wide Win32 hotkey (`RegisterHotKey`) captures active window + open browser tabs atomically into an always-on-top dark overlay with instant focus and `#tag` extraction, rendering diamond markers on the timeline.

### Browser Sync, Context Engine & Workspace Restore
- **Automatic Context Clustering (`±90s` + `10m` Merge)** — `ContextClusterEngine` automatically links browser research tabs within `±90s` of active desktop editors/tools (`VS Code`, `Visual Studio`, `SumatraPDF`, `Terminal`, etc.) into named Context Clusters and merges returns to the same project within 10 minutes.
- **Upgraded MV3 Extension (`popup.html`, `options.html`, Tab Groups)** — Includes a dark toolbar popup (live connection badge, pause toggle, quick pin, open desktop app), domain/title blocklist options page, `chrome.storage.local` **500-event offline queue** with exponential backoff replay, and `RESTORE_WORKSPACE` with **Chrome Tab Groups (`Rewind - [Timestamp]`)**.
- **One-Click Workspace Restore & Pre-Restore Drawer** — Relaunches non-running desktop apps safely (preserving UWP AUMIDs, VS Code workspaces, VLC timestamps, File Explorer folders, and `SetWindowPlacement` multi-monitor clamping), and displays a checklist confirmation modal before reopening heavy sessions (`> 8` tabs or `> 2` desktop apps).

### Privacy, Performance & Storage Management
- **Smart Auto-Pause & Noise Filtering** — Uses low-overhead `SetWinEventHook` (`EVENT_SYSTEM_FOREGROUND` / `EVENT_OBJECT_NAMECHANGE`), `WTSRegisterSessionNotification` lock detection, and `GetLastInputInfo` 3-minute idle suspension. Strips tracking query params (`utm_*`, `fbclid`, `gclid`, `ref`), ignores `newtab`/`about:blank`/`Task Switching`, and filters `< 3s` tab/window flickers via a configurable `1–10s` dwell debouncer.
- **Incognito Shield & Privacy Blocklist (`AUTO_PAUSED`)** — Drops Incognito/InPrivate events inside the extension and auto-pauses (`0` rows logged) whenever a password manager (`Bitwarden.exe`, `1Password.exe`, `KeePass.exe`, `KeePassXC.exe`), `/login|/signin|/checkout|accounts\.google\.com`, banking domain, or custom regex rule matches.
- **Global Pause Hotkey (`Ctrl+Shift+P`) & Tray Controls** — Instant toggle between `ACTIVE` and `MANUALLY_PAUSED` (plus timed `15 mins` / `1 hour` pauses) synced cleanly to the browser toolbar badge (`AUTO` / `PAUS`).
- **Storage Cap & Compression Pipeline** — Hourly background pruner enforces retention (`7`, `14`, `30`, `90` days, or `Unlimited`; preserving Pinned Moments by default) and `< 90%` of the configurable `500 MB – 50 GB` storage cap (default `5 GB`) with `PRAGMA incremental_vacuum`, `ZstdSharp.Port` archival compression, and `SkiaSharp` WebP (`1280px` max width) + `SSIM > 0.97` frame deduplication.

### Summaries & Exports
- **Daily Recap Dashboard** — Computes and caches (`daily_recaps`) Total Active Time, custom-painted horizontal bar charts for Top Desktop Apps & Top 10 Domains, Context Clusters, Key Pages Visited, and Pinned Moments with direct cluster jump.
- **Scoped Markdown & Lossless JSON (`v2.0`) Exporter** — Export by Date Range, Context Cluster, Search Results, or Pinned Moments with privacy toggles (`Include Raw URLs`, `Dwell Times`, `Desktop Apps`) into clean `.md` (Obsidian/Notion/GitHub) or `schema_version: "2.0"` `.json`.

## Keyboard Shortcuts

| Shortcut | Scope | Action |
| :--- | :--- | :--- |
| `Ctrl+Shift+M` | System-wide (Global) | Open floating **Pin Moment** overlay & capture active context |
| `Ctrl+Shift+P` | System-wide (Global) | Toggle **Manual Pause / Resume** (`PAUSE_STATE` syncs to browser badge) |
| `Left` / `Right` | Timeline Scrubber | Step backward / forward by 1 snapshot |
| `Shift+Left` / `Shift+Right` | Timeline Scrubber | Step backward / forward by 15 minutes |
| `Home` / `End` | Timeline Scrubber | Jump to first / last snapshot of the selected date |

## Architecture

```mermaid
flowchart LR
    UI["MainForm (Dark Mode) + TimelineScrubber + TrayAppContext"] --> TM["TelemetryMonitor (SetWinEventHook + Idle + WTS Lock)"]
    TM --> PE["PrivacyEngine (Rules + Incognito + Auto/Manual Pause)"]
    UI --> SQE["SearchQueryEngine (NL Temporal + FTS5 BM25 + Fuzzy)"]
    UI --> REC["DailyRecapService & ExportService (.md / JSON v2.0)"]
    PE --> DB["SqliteRecallStore (WAL + FTS5 + ContextClusterEngine + Zstd)"]
    UI --> SM["StorageMaintenanceService (Cap Pruner + WebP/SSIM + Zstd)"]
    UI --> SS["SnapshotStore (DPAPI CurrentUser JSON + 30-History)"]
    UI --> SR["SessionRestorer (Monitor Clamp + UWP AUMID + App Relaunch)"]
    UI --> BB["BrowserBridgeServer (NamedPipe CurrentUserOnly v2.0 IPC)"]
    BB <-->|"stdio <-> NamedPipe"| MV3["ProjectRewind.Extension (Popup, Options, 500-Event Offline Queue, Tab Groups)"]
```

## Project Structure

```text
ProjectRewind.slnx
├── src/ProjectRewind.App/               # Desktop app (net10.0-windows, Microsoft.Data.Sqlite, SkiaSharp, ZstdSharp.Port)
│   ├── Program.cs                       # Native Messaging relay, Per-Monitor V2 DPI, single-instance mutex
│   ├── MainForm.cs                      # High-contrast dark-mode dashboard, search bar, workspace/cluster preview
│   ├── TrayAppContext.cs                # System tray menu, global Ctrl+Shift+P/M hotkeys, WTS lock, shutdown monitor
│   ├── TimelineScrubberControl.cs       # Virtualized 24h/1h/15m scrubber, heatmap, orange pin markers, 25ms debounce
│   ├── PinMomentOverlayForm.cs          # Always-on-top quick-note & #tag pin capture overlay
│   ├── SearchQueryEngine.cs             # Deterministic temporal/entity parser, BM25 FTS5 & Levenshtein fuzzy search
│   ├── ContextClusterEngine.cs          # ±90s desktop/browser co-occurrence & 10-minute project return merge
│   ├── TelemetryMonitor.cs              # Win32 foreground/title hooks, 1-10s dwell debouncer, 3m idle tracker
│   ├── PrivacyEngine.cs & PrivacyRulesForm.cs  # Regex/app blocklist CRUD & ACTIVE/AUTO_PAUSED/MANUALLY_PAUSED FSM
│   ├── UrlNormalizer.cs                 # Tracking parameter stripping & noise URL exclusion
│   ├── SqliteRecallStore.cs             # WAL + FTS5 triggers, v1->v3 migrations, clusters, recaps, FIFO pruner
│   ├── StorageMaintenanceService.cs     # Hourly disk-cap pruner, Zstd payload archival, WebP + SSIM dedup
│   ├── DailyRecapService.cs & DailyRecapForm.cs  # Daily metrics rollup cache & bar-chart dashboard
│   ├── ExportService.cs & ExportModalForm.cs     # Scoped Markdown & lossless JSON 2.0 exporter
│   ├── StorageSettingsForm.cs           # 500MB-50GB cap slider & retention policy controls
│   ├── WorkspaceRestoreDialog.cs        # Pre-Restore Confirmation drawer (>8 tabs or >2 desktop apps)
│   ├── WindowCapture.cs & ExplorerCapture.cs & InAppStateResolver.cs & FirefoxSessionReader.cs
│   ├── BrowserBridge.cs & SessionRestorer.cs & SnapshotStore.cs & SettingsStore.cs
│   └── NativeMethods.cs & Models.cs & app.ico
├── ProjectRewind.Extension/             # Chromium MV3 extension
│   ├── manifest.json                    # Permissions: tabs, tabGroups, scripting, nativeMessaging, alarms, system.display, storage
│   ├── background.js                    # v2.0 IPC, 500-event offline queue, exponential backoff, Tab Groups
│   ├── popup.html & popup.js            # Connection badge, pause toggle, quick pin, open desktop app
│   ├── options.html & options.js        # Domain & title regex blocklist editor synced to desktop SQLite
│   └── icons/                           # 16px, 48px, and 128px monochrome icons
├── desktop-ui/                          # Editorial Electron + React + Framer Motion desktop UI shell
├── saas-ui/                             # Dual-surface emerald React + Framer Motion B2B UI architecture
├── installer/
│   └── ProjectRewind.iss                # Inno Setup 6 x64 installer template + Native Messaging registry setup
└── tests/ProjectRewind.Tests/           # xUnit suite (79 tests across Phases 0–5 + 50k search benchmark)
```

## Quick Start

### Option 1 — Portable Release (End Users, No `.NET` Install Needed)
1. Download **`ProjectRewind-v6.0.0-win-x64.zip`** (or standalone **`ProjectRewind.App.exe`**) from [Releases](../../releases/tag/v6.0.0).
2. Extract to a permanent folder and run `ProjectRewind.App.exe`.
3. *(Optional Browser Sync)* Click **Browser Extension...**, open `chrome://extensions` or `edge://extensions`, turn ON **Developer mode**, and load the extracted `ProjectRewind.Extension/` folder.

### Option 2 — Build, Test & Package from Source (Developers)

**Prerequisites:** Windows 10/11 (x64), [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0), and *(optional for installer)* [Inno Setup 6](https://jrsoftware.org/isinfo.php).

```powershell
# Clone and run full test suite (79 tests including 50k-row latency check)
git clone https://github.com/srujanreddie/project-rewind.git
cd project-rewind
dotnet test tests/ProjectRewind.Tests/ProjectRewind.Tests.csproj -c Release

# Run desktop app from source
dotnet run --project src/ProjectRewind.App/ProjectRewind.App.csproj -c Release

# Publish compressed self-contained single-file executable (~58 MB)
dotnet publish src/ProjectRewind.App/ProjectRewind.App.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -p:DebugType=None -p:DebugSymbols=false -o publish/win-x64

# Optional: build Windows installer via Inno Setup 6
iscc installer\ProjectRewind.iss
```

## Known Windows OS Boundaries

- **Private In-Memory App State:** External tools cannot snapshot private RAM inside arbitrary apps (unsaved in-memory buffers, audio playback state, or logged-in ephemeral views). Built-in app session restore or Windows Hibernate (`shutdown /h`) covers raw RAM state.
- **Elevated (Admin) Windows:** Running at standard Medium integrity respects Windows UIPI; command lines and placement changes for High-integrity admin windows are skipped gracefully.
- **Virtual Desktops:** Captures the active virtual desktop cleanly (`DWMWA_CLOAKED` filters inactive desktop windows).

## License

Released under the [MIT License](LICENSE).
