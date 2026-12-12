export interface CapturedWindow {
  executablePath: string
  arguments?: string | null
  aumid?: string | null
  normalBounds: { left: number; top: number; width: number; height: number }
  showCmd: number
  windowTitle?: string | null
}

export interface CapturedExplorerWindow {
  folderPath: string
  normalBounds: { left: number; top: number; width: number; height: number }
  showCmd: number
}

export interface CapturedBrowserTab {
  index: number
  url: string
  active: boolean
  pinned: boolean
  scrollX: number
  scrollY: number
  title?: string | null
}

export interface CapturedBrowserWindow {
  left: number
  top: number
  width: number
  height: number
  state: string
  tabs: CapturedBrowserTab[]
}

export interface CapturedBrowserSession {
  browser: string
  windows: CapturedBrowserWindow[]
}

export interface SessionSnapshot {
  capturedAtUtc: string
  windows: CapturedWindow[]
  explorerWindows: CapturedExplorerWindow[]
  browsers?: CapturedBrowserSession[] | null
}

export interface NamedWorkspace {
  id: string
  name: string
  snapshot: SessionSnapshot
}

export interface AutoSaveHistoryEntry {
  id: string
  snapshot: SessionSnapshot
}

export interface RecallTabEntry {
  windowId: number
  tabIndex: number
  url: string
  normalizedUrl: string
  title: string
  domain: string
  isActive: boolean
  dwellMs: number
}

export interface ClipboardSnippetRecord {
  id: number
  snapshotId: number
  capturedUtcMs: number
  kind: string
  appName: string
  windowTitle: string
  content: string
  redactedCount: number
}

export interface RecallSnapshotRecord {
  id: number
  timestampUtcMs: number
  activeAppName: string
  activeWindowTitle: string
  activeExePath?: string | null
  activeDocPath?: string | null
  idleDurationMs: number
  contextClusterId?: number | null
  dwellMs: number
  browserTabs: RecallTabEntry[]
  clipboardSnippets?: ClipboardSnippetRecord[] | null
}

export interface PinnedMomentRecord {
  id: number
  snapshotId: number
  createdUtcMs: number
  note: string
  tags?: string | null
  snapshotTimestampUtcMs: number
  activeAppName: string
  activeWindowTitle: string
}

export interface TimelineBucketItem {
  snapshotId: number
  timestampUtcMs: number
  dwellMs: number
  idleDurationMs: number
  activeAppName: number | string
  activeWindowTitle: string
  clusterLabel?: string | null
  hasPin: boolean
  clipboardCount: number
}

export interface TimelineDayBucket {
  localDate: string
  startUtcMs: number
  endUtcMs: number
  snapshots: TimelineBucketItem[]
  pinnedMoments: PinnedMomentRecord[]
}

export interface RecallSearchHit {
  snapshotId: number
  timestampUtcMs: number
  activeAppName: string
  activeWindowTitle: string
  matchedUrl?: string | null
  matchedDomain?: string | null
  pinnedNote?: string | null
  snippet: string
  score: number
  isPinned: boolean
}

export interface ContextClusterSummary {
  id: number
  label: string
  primaryApp: string
  clusterKey: string
  dominantDomain?: string | null
  startedUtcMs: number
  endedUtcMs: number
  totalDwellMs: number
  snapshotCount: number
  linkedTabCount: number
}

export interface DailyMetricItem {
  name: string
  dwellMs: number
  visitCount: number
  sampleUrl?: string | null
}

export interface DailyRecapReport {
  date: string
  totalActiveMs: number
  topDomains: DailyMetricItem[]
  topApps: DailyMetricItem[]
  clusters: ContextClusterSummary[]
  keyPagesVisited: DailyMetricItem[]
  pinnedMoments: PinnedMomentRecord[]
}

export interface PrivacyRule {
  id: number
  ruleType: string
  pattern: string
  isEnabled: boolean
}

export interface AppSettingsState {
  autoSaveEnabled: boolean
  autoSaveIntervalSeconds: number
  minimizeToTrayOnClose: boolean
  dwellDebounceSeconds: number
  idleTimeoutSeconds: number
  pauseHotkey: string
  pinHotkey: string
  maxStorageCapMb: number
  retentionDays: number
  prunePinnedMoments: boolean
  layoutPreset: number
  startWithWindows: boolean
}

export interface RestoreSummary {
  snapshotFound: boolean
  appsRestored: number
  explorerRestored: number
  alreadyRunningSkipped: number
  missingOrFailedSkipped: number
  repositionSkippedOrElevated: number
  browserWindowsRestored: number
  errorMessage?: string | null
}

export interface AppBridgeState {
  settings: AppSettingsState
  recordingStatus: {
    state: 'ACTIVE' | 'AUTO_PAUSED' | 'MANUALLY_PAUSED'
    reason?: string | null
    manualPauseUntilUtc?: string | null
  }
  connectedBrowsers: string[]
  lastSavedAtUtc?: string | null
  nextAutoSaveAtUtc?: string | null
  hasPendingRestore: boolean
  latestAutoSave?: SessionSnapshot | null
  workspaces: NamedWorkspace[]
  autoSaveHistory: AutoSaveHistoryEntry[]
  clusters: ContextClusterSummary[]
  recordedDates: string[]
  todayBucket: TimelineDayBucket
  todayRecap: DailyRecapReport
  privacyRules: PrivacyRule[]
  dataDirectory: string
  dataDirectorySizeBytes: number
  isFullScreen?: boolean
}

interface WebViewHost {
  postMessage: (msg: unknown) => void
  addEventListener: (type: 'message', listener: (ev: { data: unknown }) => void) => void
  removeEventListener: (type: 'message', listener: (ev: { data: unknown }) => void) => void
}

declare global {
  interface Window {
    chrome?: {
      webview?: WebViewHost
    }
  }
}

const pending = new Map<
  string,
  { resolve: (data: unknown) => void; reject: (err: Error) => void }
>()
const eventListeners = new Set<(eventName: string, payload: unknown) => void>()
let listenerAttached = false
let seq = 0

function ensureListener() {
  const wv = window.chrome?.webview
  if (!wv || listenerAttached) return
  listenerAttached = true
  wv.addEventListener('message', (ev) => {
    const data = ev.data as Record<string, unknown> | null
    if (!data || typeof data !== 'object') return

    if (typeof data.id === 'string' && pending.has(data.id)) {
      const entry = pending.get(data.id)!
      pending.delete(data.id)
      if (data.ok) {
        entry.resolve(data.data)
      } else {
        entry.reject(new Error(typeof data.error === 'string' ? data.error : 'Bridge error'))
      }
      return
    }

    if (typeof data.type === 'string') {
      for (const cb of eventListeners) {
        cb(data.type, data.payload)
      }
    }
  })
}

export function isEmbeddedInDesktop(): boolean {
  return Boolean(window.chrome?.webview)
}

export function invokeRewind<T = unknown>(
  method: string,
  params?: Record<string, unknown>,
): Promise<T> {
  const wv = window.chrome?.webview
  if (!wv) {
    return Promise.reject(new Error('Desktop WebView2 host is not attached.'))
  }

  ensureListener()
  const id = `req_${++seq}_${Date.now()}`
  return new Promise<T>((resolve, reject) => {
    pending.set(id, {
      resolve: (d) => resolve(d as T),
      reject,
    })
    wv.postMessage({ id, method, params: params ?? {} })
  })
}

export function subscribeRewindEvents(
  handler: (eventName: string, payload: unknown) => void,
): () => void {
  ensureListener()
  eventListeners.add(handler)
  return () => {
    eventListeners.delete(handler)
  }
}
