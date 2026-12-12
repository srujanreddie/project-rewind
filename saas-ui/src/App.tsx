import { useEffect, useState } from 'react'
import {
  invokeRewind,
  isEmbeddedInDesktop,
  subscribeRewindEvents,
  type AppBridgeState,
  type PinnedMomentRecord,
  type RecallSnapshotRecord,
  type TimelineDayBucket,
} from './bridge/rewindBridge'
import { TopNavBar, type TopNavLink } from './components/shell'
import { ClustersRecapView } from './views/ClustersRecapView'
import { PrivacySettingsView } from './views/PrivacySettingsView'
import { SearchClipsView } from './views/SearchClipsView'
import { TimelineLiveView } from './views/TimelineLiveView'

const NAV_LINKS: TopNavLink[] = [
  { id: 'timeline', label: 'Timeline & Live' },
  { id: 'search', label: 'Search & Clips' },
  { id: 'clusters', label: 'Clusters & Recap' },
  { id: 'settings', label: 'Privacy & Settings' },
]

function todayDateString(): string {
  const now = new Date()
  const y = now.getFullYear()
  const m = String(now.getMonth() + 1).padStart(2, '0')
  const d = String(now.getDate()).padStart(2, '0')
  return `${y}-${m}-${d}`
}

const EMPTY_STATE: AppBridgeState = {
  settings: {
    autoSaveEnabled: true,
    autoSaveIntervalSeconds: 10,
    minimizeToTrayOnClose: true,
    dwellDebounceSeconds: 3,
    idleTimeoutSeconds: 180,
    pauseHotkey: 'Ctrl+Shift+P',
    pinHotkey: 'Ctrl+Shift+M',
    maxStorageCapMb: 5120,
    retentionDays: 30,
    prunePinnedMoments: false,
    layoutPreset: 0,
    startWithWindows: false,
  },
  recordingStatus: { state: 'ACTIVE' },
  connectedBrowsers: [],
  hasPendingRestore: false,
  workspaces: [],
  autoSaveHistory: [],
  clusters: [],
  recordedDates: [],
  todayBucket: {
    localDate: todayDateString(),
    startUtcMs: Date.now() - 86400000,
    endUtcMs: Date.now(),
    snapshots: [],
    pinnedMoments: [],
  },
  todayRecap: {
    date: todayDateString(),
    totalActiveMs: 0,
    topDomains: [],
    topApps: [],
    clusters: [],
    keyPagesVisited: [],
    pinnedMoments: [],
  },
  privacyRules: [],
  dataDirectory: '',
  dataDirectorySizeBytes: 0,
}

export function App() {
  const [activeNav, setActiveNav] = useState<string>('timeline')
  const [state, setState] = useState<AppBridgeState>(EMPTY_STATE)
  const [selectedDate, setSelectedDate] = useState<string>(todayDateString())
  const [bucket, setBucket] = useState<TimelineDayBucket>(EMPTY_STATE.todayBucket)
  const [selectedSnapshot, setSelectedSnapshot] = useState<RecallSnapshotRecord | null>(null)
  const [selectedPin, setSelectedPin] = useState<PinnedMomentRecord | null>(null)
  const [browserFullScreen, setBrowserFullScreen] = useState<boolean>(false)
  const [statusMessage, setStatusMessage] = useState<string>('Ready')

  const isFullScreen = isEmbeddedInDesktop() ? Boolean(state.isFullScreen) : browserFullScreen

  const loadSnapshotDetail = async (snapshotId: number) => {
    const res = await invokeRewind<{
      snapshot: RecallSnapshotRecord | null
      pin: PinnedMomentRecord | null
    }>('getSnapshotDetail', { snapshotId })
    setSelectedSnapshot(res.snapshot)
    setSelectedPin(res.pin)
  }

  const handleSelectDate = async (date: string) => {
    setSelectedDate(date)
    const nextBucket = await invokeRewind<TimelineDayBucket>('getTimelineDay', { date })
    setBucket(nextBucket)
    const latest = nextBucket.snapshots[nextBucket.snapshots.length - 1]
    if (latest) {
      await loadSnapshotDetail(latest.snapshotId)
    } else {
      setSelectedSnapshot(null)
      setSelectedPin(null)
    }
  }

  useEffect(() => {
    if (!isEmbeddedInDesktop()) return

    void invokeRewind<AppBridgeState>('getState').then((initial) => {
      setState(initial)
      setBucket(initial.todayBucket)
      const latest = initial.todayBucket.snapshots[initial.todayBucket.snapshots.length - 1]
      if (latest) {
        void loadSnapshotDetail(latest.snapshotId)
      }
    })

    return subscribeRewindEvents((eventName, payload) => {
      if (eventName === 'stateUpdated' && payload && typeof payload === 'object') {
        const next = payload as AppBridgeState
        setState(next)
        if (next.todayBucket.localDate === selectedDate) {
          setBucket(next.todayBucket)
        }
      } else if (eventName === 'statusMessage' && payload && typeof payload === 'object') {
        const msg = (payload as { message?: string }).message
        if (msg) setStatusMessage(msg)
      }
    })
  }, [selectedDate])

  const handleSaveSnapshotNow = async () => {
    const res = await invokeRewind<{ state: AppBridgeState }>('saveSnapshotNow')
    setState(res.state)
    setStatusMessage('Saved current desktop & browser snapshot.')
  }

  const handleToggleFullScreen = async () => {
    if (isEmbeddedInDesktop()) {
      const res = await invokeRewind<{ isFullScreen: boolean; state: AppBridgeState }>(
        'toggleFullScreen',
      )
      setState(res.state)
      setStatusMessage(
        res.isFullScreen
          ? 'Full screen mode enabled (press F11 or Esc to exit).'
          : 'Exited full screen mode.',
      )
      return
    }

    if (document.fullscreenElement) {
      await document.exitFullscreen()
    } else {
      await document.documentElement.requestFullscreen()
    }
  }

  useEffect(() => {
    const onFsChange = () => setBrowserFullScreen(Boolean(document.fullscreenElement))
    const onKeyDown = (e: KeyboardEvent) => {
      if (e.key === 'F11' && !isEmbeddedInDesktop()) {
        e.preventDefault()
        void handleToggleFullScreen()
      } else if (e.key === 'Escape' && isEmbeddedInDesktop() && state.isFullScreen) {
        e.preventDefault()
        void invokeRewind<{ isFullScreen: boolean; state: AppBridgeState }>('setFullScreen', {
          enabled: false,
        }).then((res) => {
          setState(res.state)
          setStatusMessage('Exited full screen mode.')
        })
      }
    }

    document.addEventListener('fullscreenchange', onFsChange)
    window.addEventListener('keydown', onKeyDown)
    return () => {
      document.removeEventListener('fullscreenchange', onFsChange)
      window.removeEventListener('keydown', onKeyDown)
    }
  }, [state.isFullScreen])

  const handleJumpFromSearch = async (snapshotId: number, timestampUtcMs: number) => {
    const dt = new Date(timestampUtcMs)
    const y = dt.getFullYear()
    const m = String(dt.getMonth() + 1).padStart(2, '0')
    const d = String(dt.getDate()).padStart(2, '0')
    const dateStr = `${y}-${m}-${d}`
    setSelectedDate(dateStr)
    const targetBucket = await invokeRewind<TimelineDayBucket>('getTimelineDay', { date: dateStr })
    setBucket(targetBucket)
    await loadSnapshotDetail(snapshotId)
    setActiveNav('timeline')
  }

  return (
    <div className="min-h-screen bg-[#0A0F0D] pb-9 text-white">
      <TopNavBar
        surface="dark"
        links={NAV_LINKS}
        activeLinkId={activeNav}
        onSelectLink={setActiveNav}
        onSearchClick={() => setActiveNav('search')}
        onMailClick={() => void invokeRewind('showBrowserExtensionSetup')}
        onActionIconClick={() => void invokeRewind('openDataFolder')}
        isFullScreen={isFullScreen}
        onToggleFullScreen={() => void handleToggleFullScreen()}
        ctaLabel="Save Snapshot"
        onCtaClick={() => void handleSaveSnapshotNow()}
        brandSlot={
          <div className="flex items-center gap-3">
            <span className="text-base font-bold tracking-tight text-white">
              Project <span className="text-[#00E5A0]">Rewind</span>
            </span>
            <span
              className={`rounded-md border px-2 py-0.5 text-[10px] font-bold uppercase tracking-wider ${
                state.recordingStatus.state === 'ACTIVE'
                  ? 'border-[#00E5A0]/35 bg-[#00E5A0]/12 text-[#00E5A0]'
                  : 'border-white/15 bg-white/8 text-[#94A39E]'
              }`}
            >
              {state.recordingStatus.state}
            </span>
          </div>
        }
      />

      {activeNav === 'timeline' && (
        <TimelineLiveView
          state={state}
          bucket={bucket}
          selectedDate={selectedDate}
          selectedSnapshot={selectedSnapshot}
          selectedPin={selectedPin}
          onSelectDate={(d) => void handleSelectDate(d)}
          onSelectSnapshotId={(sid) => void loadSnapshotDetail(sid)}
          onStateChanged={setState}
          onStatus={setStatusMessage}
        />
      )}

      {activeNav === 'search' && (
        <SearchClipsView
          onJumpToSnapshot={(sid, ts) => void handleJumpFromSearch(sid, ts)}
          onStatus={setStatusMessage}
        />
      )}

      {activeNav === 'clusters' && (
        <ClustersRecapView state={state} onStatus={setStatusMessage} />
      )}

      {activeNav === 'settings' && (
        <PrivacySettingsView
          state={state}
          onStateChanged={setState}
          onStatus={setStatusMessage}
        />
      )}

      {/* Fixed Bottom Status Strip */}
      <footer className="fixed inset-x-0 bottom-0 z-40 flex h-9 items-center justify-between border-t border-white/10 bg-[#0A0F0D]/95 px-5 text-[11px] text-[#94A39E] backdrop-blur-md">
        <span className="truncate text-white/90">{statusMessage}</span>
        <div className="flex shrink-0 items-center gap-4 tabular-nums">
          <span>
            Bridge:{' '}
            {state.connectedBrowsers.length > 0
              ? state.connectedBrowsers.join(', ')
              : 'Disconnected'}
          </span>
          <span>
            Last Saved:{' '}
            {state.lastSavedAtUtc
              ? new Date(state.lastSavedAtUtc).toLocaleTimeString()
              : 'Never'}
          </span>
        </div>
      </footer>
    </div>
  )
}

export default App
