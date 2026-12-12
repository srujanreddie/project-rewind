import { useMemo, useState } from 'react'
import {
  Bookmark,
  Clipboard,
  Copy,
  Folder,
  Globe,
  Monitor,
  Pause,
  Play,
  Plus,
  RefreshCw,
  RotateCcw,
  Trash2,
} from 'lucide-react'
import {
  invokeRewind,
  type AppBridgeState,
  type PinnedMomentRecord,
  type RecallSnapshotRecord,
  type RestoreSummary,
  type SessionSnapshot,
  type TimelineBucketItem,
  type TimelineDayBucket,
} from '../bridge/rewindBridge'
import { AccentHeading, SectionEyebrow, SectionTabBar } from '../components/shell'
import { CategoryBadgePill, MintActionLink } from '../components/ui'

export interface TimelineLiveViewProps {
  state: AppBridgeState
  bucket: TimelineDayBucket
  selectedDate: string
  selectedSnapshot: RecallSnapshotRecord | null
  selectedPin: PinnedMomentRecord | null
  onSelectDate: (date: string) => void
  onSelectSnapshotId: (snapshotId: number) => void
  onStateChanged: (next: AppBridgeState) => void
  onStatus: (msg: string) => void
}

const LAYOUT_OPTIONS = [
  { id: 0, label: 'Saved Pixels' },
  { id: 1, label: '60/40 Editor + Browser' },
  { id: 2, label: '50/50 Split' },
  { id: 3, label: '3-Pane Focus Grid' },
  { id: 4, label: 'Proportional Screen Fit' },
]

function formatTime(utcMs: number): string {
  return new Date(utcMs).toLocaleTimeString([], {
    hour: '2-digit',
    minute: '2-digit',
    second: '2-digit',
  })
}

function formatRestoreMessage(summary: RestoreSummary): string {
  if (summary.errorMessage) return summary.errorMessage
  return `Restored ${summary.appsRestored} app(s), ${summary.explorerRestored} folder(s), ${summary.browserWindowsRestored} browser window(s).`
}

export function TimelineLiveView({
  state,
  bucket,
  selectedDate,
  selectedSnapshot,
  selectedPin,
  onSelectDate,
  onSelectSnapshotId,
  onStateChanged,
  onStatus,
}: TimelineLiveViewProps) {
  const [zoomMode, setZoomMode] = useState<'24h' | '1h' | '15m'>('24h')
  const [pinNote, setPinNote] = useState('')
  const [workspaceTab, setWorkspaceTab] = useState<'workspaces' | 'live' | 'history'>('workspaces')
  const [selectedWorkspaceId, setSelectedWorkspaceId] = useState<string>('latest')
  const [newWorkspaceName, setNewWorkspaceName] = useState('')
  const [liveSnapshot, setLiveSnapshot] = useState<SessionSnapshot | null>(null)
  const [busy, setBusy] = useState(false)

  const snapshots = bucket.snapshots ?? []
  const windowRange = useMemo(() => {
    const daySpan = bucket.endUtcMs - bucket.startUtcMs
    if (daySpan <= 0) return { start: bucket.startUtcMs, end: bucket.endUtcMs }

    const anchorMs = selectedSnapshot?.timestampUtcMs ?? snapshots[snapshots.length - 1]?.timestampUtcMs ?? bucket.endUtcMs
    if (zoomMode === '24h') return { start: bucket.startUtcMs, end: bucket.endUtcMs }

    const half = zoomMode === '1h' ? 30 * 60 * 1000 : 7.5 * 60 * 1000
    const start = Math.max(bucket.startUtcMs, anchorMs - half)
    const end = Math.min(bucket.endUtcMs, start + half * 2)
    return { start, end: Math.max(start + 1, end) }
  }, [bucket, selectedSnapshot, snapshots, zoomMode])

  const selectedSessionSnapshot: { title: string; snapshot: SessionSnapshot | null; clearPending: boolean } = useMemo(() => {
    if (workspaceTab === 'live') {
      return { title: 'Live Desktop Preview', snapshot: liveSnapshot, clearPending: false }
    }
    if (workspaceTab === 'history') {
      const entry = state.autoSaveHistory.find((h) => h.id === selectedWorkspaceId) ?? state.autoSaveHistory[0]
      return {
        title: entry ? `Auto-Save @ ${new Date(entry.snapshot.capturedAtUtc).toLocaleTimeString()}` : 'Auto-Save History',
        snapshot: entry?.snapshot ?? null,
        clearPending: false,
      }
    }
    if (selectedWorkspaceId === 'latest') {
      return {
        title: state.hasPendingRestore ? 'Pre-Restart Session Ready' : 'Latest Auto-Save',
        snapshot: state.latestAutoSave ?? null,
        clearPending: state.hasPendingRestore,
      }
    }
    const ws = state.workspaces.find((w) => w.id === selectedWorkspaceId) ?? state.workspaces[0]
    return {
      title: ws ? `Workspace: ${ws.name}` : 'Latest Auto-Save',
      snapshot: ws?.snapshot ?? state.latestAutoSave ?? null,
      clearPending: false,
    }
  }, [workspaceTab, liveSnapshot, state, selectedWorkspaceId])

  const handleTogglePause = async () => {
    const next = await invokeRewind<AppBridgeState>('togglePause')
    onStateChanged(next)
    onStatus(
      next.recordingStatus.state === 'MANUALLY_PAUSED'
        ? 'Recording paused manually.'
        : 'Recording resumed.',
    )
  }

  const handlePinMoment = async () => {
    setBusy(true)
    try {
      const res = await invokeRewind<{ state: AppBridgeState }>('pinMoment', {
        note: pinNote.trim(),
      })
      setPinNote('')
      onStateChanged(res.state)
      onStatus('Pinned moment captured.')
    } finally {
      setBusy(false)
    }
  }

  const handleLayoutChange = async (layoutPreset: number) => {
    const next = await invokeRewind<AppBridgeState>('updateSettings', { layoutPreset })
    onStateChanged(next)
    onStatus(`Restore layout set to ${LAYOUT_OPTIONS.find((o) => o.id === layoutPreset)?.label ?? 'Custom'}.`)
  }

  const handleRestoreLatest = async () => {
    setBusy(true)
    try {
      const summary = await invokeRewind<RestoreSummary>('restoreLatestAutoSave')
      onStatus(formatRestoreMessage(summary))
    } finally {
      setBusy(false)
    }
  }

  const handleRestoreTimelineSnapshot = async () => {
    if (!selectedSnapshot) return
    setBusy(true)
    try {
      const summary = await invokeRewind<RestoreSummary>('restoreRecallSnapshot', {
        snapshotId: selectedSnapshot.id,
      })
      onStatus(formatRestoreMessage(summary))
    } finally {
      setBusy(false)
    }
  }

  const handleCopySnippet = async (text: string) => {
    await invokeRewind('copyClipboardSnippet', { text })
    onStatus('Copied snippet back to Windows clipboard.')
  }

  const handleRefreshLive = async () => {
    setBusy(true)
    try {
      const snap = await invokeRewind<SessionSnapshot>('captureLivePreview')
      setLiveSnapshot(snap)
      setWorkspaceTab('live')
      onStatus(`Captured live preview (${snap.windows.length} windows).`)
    } finally {
      setBusy(false)
    }
  }

  const handleSaveWorkspace = async () => {
    if (!newWorkspaceName.trim()) {
      onStatus('Enter a workspace name first.')
      return
    }
    setBusy(true)
    try {
      const res = await invokeRewind<{ state: AppBridgeState }>('saveWorkspace', {
        name: newWorkspaceName.trim(),
      })
      setNewWorkspaceName('')
      onStateChanged(res.state)
      onStatus('Workspace saved.')
    } finally {
      setBusy(false)
    }
  }

  const handleDeleteWorkspace = async (id: string) => {
    const res = await invokeRewind<{ state: AppBridgeState }>('deleteWorkspace', { id })
    setSelectedWorkspaceId('latest')
    onStateChanged(res.state)
    onStatus('Workspace deleted.')
  }

  const handleRestoreSelectedSession = async () => {
    if (!selectedSessionSnapshot.snapshot) return
    setBusy(true)
    try {
      const summary = await invokeRewind<RestoreSummary>('restoreSnapshot', {
        snapshot: selectedSessionSnapshot.snapshot,
        clearPending: selectedSessionSnapshot.clearPending,
      })
      onStatus(formatRestoreMessage(summary))
    } finally {
      setBusy(false)
    }
  }

  const isPaused = state.recordingStatus.state !== 'ACTIVE'
  const span = Math.max(1, windowRange.end - windowRange.start)

  return (
    <div>
      {/* Dark Obsidian Canvas: Controls + Timeline Scrubber + Snapshot Inspector */}
      <section className="bg-obsidian-grid border-b border-white/8 py-8 lg:py-10">
        <div className="mx-auto max-w-7xl space-y-6 px-5 lg:px-8">
          <div className="flex flex-wrap items-end justify-between gap-4">
            <div>
              <SectionEyebrow index="01" label="Live Session & Time Capsule" surface="dark" />
              <AccentHeading
                as="h1"
                surface="dark"
                className="mt-2 text-2xl lg:text-3xl"
                segments={[
                  { text: 'Workflow ' },
                  { text: 'Timeline', accent: true },
                  { text: ' & Moment Restore' },
                ]}
              />
            </div>

            <div className="flex flex-wrap items-center gap-2.5">
              <button
                type="button"
                onClick={handleTogglePause}
                className="inline-flex h-9 cursor-pointer items-center gap-2 rounded-lg border border-white/12 bg-[#121816] px-3.5 text-xs font-medium text-white transition-colors hover:border-[#00E5A0]/50"
              >
                {isPaused ? <Play className="h-3.5 w-3.5 text-[#00E5A0]" /> : <Pause className="h-3.5 w-3.5 text-[#00E5A0]" />}
                <span>{isPaused ? 'Resume' : 'Pause'} ({state.settings.pauseHotkey})</span>
              </button>

              <label className="inline-flex h-9 items-center gap-2 rounded-lg border border-white/12 bg-[#121816] px-3 text-xs text-[#94A39E]">
                <span>Layout</span>
                <select
                  value={state.settings.layoutPreset}
                  onChange={(e) => void handleLayoutChange(Number(e.target.value))}
                  aria-label="Restore layout preset"
                  className="cursor-pointer bg-transparent font-medium text-white focus:outline-none"
                >
                  {LAYOUT_OPTIONS.map((opt) => (
                    <option key={opt.id} value={opt.id} className="bg-[#121816] text-white">
                      {opt.label}
                    </option>
                  ))}
                </select>
              </label>

              <button
                type="button"
                disabled={busy}
                onClick={handleRestoreLatest}
                className="inline-flex h-9 cursor-pointer items-center gap-2 rounded-lg bg-[#00E5A0] px-4 text-xs font-semibold text-[#0A0F0D] transition-colors hover:bg-[#00CC8E] disabled:opacity-50"
              >
                <RotateCcw className="h-3.5 w-3.5" />
                <span>Restore Latest</span>
              </button>
            </div>
          </div>

          {/* Quick Pin + Timeline Scrubber Card */}
          <div className="rounded-xl border border-white/10 bg-[#121816] p-5">
            <div className="mb-4 flex flex-wrap items-center justify-between gap-3 border-b border-white/8 pb-4">
              <div className="flex flex-wrap items-center gap-2">
                <label className="text-xs text-[#94A39E]">Date</label>
                <input
                  type="date"
                  value={selectedDate}
                  onChange={(e) => e.target.value && onSelectDate(e.target.value)}
                  className="h-8 rounded-lg border border-white/12 bg-[#0A0F0D] px-2.5 text-xs text-white"
                />

                <div className="ml-2 inline-flex rounded-lg border border-white/10 bg-[#0A0F0D] p-0.5">
                  {(['24h', '1h', '15m'] as const).map((z) => (
                    <button
                      key={z}
                      type="button"
                      onClick={() => setZoomMode(z)}
                      className={`cursor-pointer rounded-md px-2.5 py-1 text-[11px] font-medium transition-colors ${
                        zoomMode === z
                          ? 'bg-[#00E5A0] text-[#0A0F0D]'
                          : 'text-[#94A39E] hover:text-white'
                      }`}
                    >
                      {z}
                    </button>
                  ))}
                </div>
              </div>

              {/* Inline Pin Moment Input */}
              <div className="flex items-center gap-2">
                <input
                  type="text"
                  value={pinNote}
                  onChange={(e) => setPinNote(e.target.value)}
                  onKeyDown={(e) => e.key === 'Enter' && void handlePinMoment()}
                  placeholder={`Pin note (${state.settings.pinHotkey})...`}
                  className="h-8 w-56 rounded-lg border border-white/12 bg-[#0A0F0D] px-3 text-xs text-white placeholder:text-[#94A39E]/60"
                />
                <button
                  type="button"
                  disabled={busy}
                  onClick={handlePinMoment}
                  className="inline-flex h-8 cursor-pointer items-center gap-1.5 rounded-lg border border-[#00E5A0]/40 bg-[#00E5A0]/12 px-3 text-xs font-medium text-[#00E5A0] transition-colors hover:bg-[#00E5A0] hover:text-[#0A0F0D]"
                >
                  <Bookmark className="h-3.5 w-3.5" />
                  <span>Pin Moment</span>
                </button>
              </div>
            </div>

            {/* Virtualized Track Bar */}
            <div className="relative h-14 w-full overflow-hidden rounded-lg border border-white/10 bg-[#0A0F0D]">
              {snapshots.length === 0 ? (
                <div className="flex h-full items-center justify-center text-xs text-[#94A39E]">
                  No captured activity for {selectedDate}
                </div>
              ) : (
                snapshots.map((item: TimelineBucketItem) => {
                  const segEnd = item.timestampUtcMs + Math.max(item.dwellMs, 15000)
                  if (segEnd < windowRange.start || item.timestampUtcMs > windowRange.end) return null

                  const leftPct = Math.max(0, Math.min(100, ((item.timestampUtcMs - windowRange.start) / span) * 100))
                  const widthPct = Math.max(0.5, Math.min(100 - leftPct, ((segEnd - item.timestampUtcMs) / span) * 100))
                  const isSelected = selectedSnapshot?.id === item.snapshotId

                  return (
                    <button
                      key={item.snapshotId}
                      type="button"
                      title={`${formatTime(item.timestampUtcMs)} · ${item.activeAppName} — ${item.activeWindowTitle}`}
                      onClick={() => onSelectSnapshotId(item.snapshotId)}
                      style={{ left: `${leftPct}%`, width: `${widthPct}%` }}
                      className={`group absolute top-2 bottom-2 cursor-pointer rounded-xs transition-all ${
                        isSelected
                          ? 'z-20 bg-[#00E5A0] ring-2 ring-white'
                          : item.hasPin
                            ? 'z-10 bg-[#00E5A0]/70 hover:bg-[#00E5A0]'
                            : 'bg-white/25 hover:bg-[#00E5A0]/60'
                      }`}
                    >
                      {item.clipboardCount > 0 && (
                        <span
                          aria-hidden="true"
                          className="absolute inset-x-0 bottom-0 h-1 bg-white"
                        />
                      )}
                    </button>
                  )
                })
              )}
            </div>

            <div className="mt-2 flex items-center justify-between text-[11px] text-[#94A39E]">
              <span>{snapshots.length} snapshot(s) · {bucket.pinnedMoments.length} pinned</span>
              <span className="flex items-center gap-4">
                <span className="inline-flex items-center gap-1.5">
                  <span className="h-2 w-2 rounded-xs bg-[#00E5A0]" /> Active / Pinned
                </span>
                <span className="inline-flex items-center gap-1.5">
                  <span className="h-1 w-3 bg-white" /> Clipboard Snippet
                </span>
              </span>
            </div>
          </div>

          {/* Selected Timeline Snapshot Inspector */}
          {selectedSnapshot && (
            <div className="grid grid-cols-1 gap-4 lg:grid-cols-12">
              <div className="rounded-xl border border-white/10 bg-[#121816] p-5 lg:col-span-7">
                <div className="mb-4 flex items-start justify-between gap-3 border-b border-white/8 pb-3">
                  <div>
                    <div className="flex items-center gap-2">
                      <CategoryBadgePill label={selectedSnapshot.activeAppName} tone="emerald" surface="dark" />
                      <span className="text-xs tabular-nums text-[#94A39E]">
                        {formatTime(selectedSnapshot.timestampUtcMs)}
                      </span>
                    </div>
                    <h3 className="mt-2 text-sm font-semibold text-white">
                      {selectedSnapshot.activeWindowTitle}
                    </h3>
                    {selectedSnapshot.activeDocPath && (
                      <p className="mt-1 truncate text-xs text-[#94A39E]">{selectedSnapshot.activeDocPath}</p>
                    )}
                  </div>

                  <MintActionLink
                    label="Restore Moment"
                    onClick={handleRestoreTimelineSnapshot}
                    surface="dark"
                  />
                </div>

                {selectedPin && (
                  <div className="mb-4 rounded-lg border border-[#00E5A0]/35 bg-[#00E5A0]/10 p-3 text-xs">
                    <span className="font-semibold text-[#00E5A0]">Pinned Note: </span>
                    <span className="text-white">{selectedPin.note}</span>
                    {selectedPin.tags && (
                      <span className="ml-2 text-[#94A39E]">{selectedPin.tags}</span>
                    )}
                  </div>
                )}

                <div className="space-y-2">
                  <p className="text-xs font-medium uppercase tracking-wider text-[#94A39E]">
                    Browser Tabs ({selectedSnapshot.browserTabs.length})
                  </p>
                  {selectedSnapshot.browserTabs.length === 0 ? (
                    <p className="text-xs text-[#94A39E]/70">No browser tabs recorded at this moment.</p>
                  ) : (
                    <ul className="max-h-44 space-y-1.5 overflow-y-auto pr-1">
                      {selectedSnapshot.browserTabs.map((tab, idx) => (
                        <li
                          key={`${tab.normalizedUrl}-${idx}`}
                          className="flex items-center justify-between gap-2 rounded-lg border border-white/6 bg-[#0A0F0D] px-3 py-2 text-xs"
                        >
                          <div className="min-w-0 flex-1">
                            <p className={`truncate font-medium ${tab.isActive ? 'text-[#00E5A0]' : 'text-white'}`}>
                              {tab.title || tab.domain}
                            </p>
                            <p className="truncate text-[11px] text-[#94A39E]">{tab.normalizedUrl}</p>
                          </div>
                          <span className="shrink-0 tabular-nums text-[11px] text-[#94A39E]">
                            {Math.max(0, Math.round(tab.dwellMs / 1000))}s
                          </span>
                        </li>
                      ))}
                    </ul>
                  )}
                </div>
              </div>

              {/* Clipboard Time Capsule Panel */}
              <div className="rounded-xl border border-white/10 bg-[#121816] p-5 lg:col-span-5">
                <div className="mb-3 flex items-center justify-between border-b border-white/8 pb-3">
                  <div className="flex items-center gap-2">
                    <Clipboard className="h-4 w-4 text-[#00E5A0]" />
                    <h3 className="text-sm font-semibold text-white">Clipboard Time Capsule</h3>
                  </div>
                  <span className="text-xs tabular-nums text-[#94A39E]">
                    {selectedSnapshot.clipboardSnippets?.length ?? 0} item(s)
                  </span>
                </div>

                {!selectedSnapshot.clipboardSnippets || selectedSnapshot.clipboardSnippets.length === 0 ? (
                  <div className="flex h-44 items-center justify-center rounded-lg border border-dashed border-white/12 bg-[#0A0F0D] p-4 text-center text-xs text-[#94A39E]">
                    No non-secret clipboard snippets captured during this snapshot.
                  </div>
                ) : (
                  <ul className="max-h-56 space-y-2.5 overflow-y-auto pr-1">
                    {selectedSnapshot.clipboardSnippets.map((clip) => (
                      <li
                        key={clip.id}
                        className="rounded-lg border border-white/8 bg-[#0A0F0D] p-3 text-xs"
                      >
                        <div className="mb-1.5 flex items-center justify-between gap-2">
                          <div className="flex items-center gap-2">
                            <CategoryBadgePill
                              label={clip.kind}
                              tone={clip.kind === 'Error' ? 'amber' : clip.kind === 'Command' ? 'emerald' : 'sky'}
                              surface="dark"
                            />
                            {clip.redactedCount > 0 && (
                              <span className="text-[10px] text-[#00E5A0]">
                                {clip.redactedCount} redacted
                              </span>
                            )}
                          </div>
                          <button
                            type="button"
                            onClick={() => void handleCopySnippet(clip.content)}
                            className="inline-flex cursor-pointer items-center gap-1 rounded border border-white/12 px-2 py-0.5 text-[11px] text-white hover:border-[#00E5A0] hover:text-[#00E5A0]"
                          >
                            <Copy className="h-3 w-3" />
                            Copy
                          </button>
                        </div>
                        <pre className="max-h-20 overflow-hidden whitespace-pre-wrap break-all font-mono text-[11px] text-[#94A39E]">
                          {clip.content}
                        </pre>
                      </li>
                    ))}
                  </ul>
                )}
              </div>
            </div>
          )}
        </div>
      </section>

      {/* Light Off-White Section: Workspaces, Live Preview & Auto-Save History */}
      <section className="bg-[#F8FAFA] py-10 text-[#0F1715]">
        <div className="mx-auto max-w-7xl space-y-6 px-5 lg:px-8">
          <div className="flex flex-wrap items-center justify-between gap-4">
            <div>
              <SectionEyebrow index="02" label="Session Manager" surface="light" />
              <AccentHeading
                as="h2"
                surface="light"
                className="mt-1.5 text-xl lg:text-2xl"
                segments={[
                  { text: 'Workspaces & ' },
                  { text: 'Saved Sessions', accent: true },
                ]}
              />
            </div>

            <div className="flex items-center gap-2">
              <input
                type="text"
                value={newWorkspaceName}
                onChange={(e) => setNewWorkspaceName(e.target.value)}
                onKeyDown={(e) => e.key === 'Enter' && void handleSaveWorkspace()}
                placeholder="Save current desktop as workspace..."
                className="h-9 w-64 rounded-lg border border-[#DCE4E2] bg-white px-3 text-xs text-[#0F1715] placeholder:text-[#52605C]/60"
              />
              <button
                type="button"
                disabled={busy}
                onClick={handleSaveWorkspace}
                className="inline-flex h-9 cursor-pointer items-center gap-1.5 rounded-lg bg-[#0F1715] px-3.5 text-xs font-medium text-white hover:bg-[#1E2926]"
              >
                <Plus className="h-3.5 w-3.5 text-[#00E5A0]" />
                <span>Save Workspace</span>
              </button>
              <button
                type="button"
                disabled={busy}
                onClick={handleRefreshLive}
                className="inline-flex h-9 cursor-pointer items-center gap-1.5 rounded-lg border border-[#DCE4E2] bg-white px-3 text-xs font-medium text-[#0F1715] hover:border-[#00CC8E]"
              >
                <RefreshCw className="h-3.5 w-3.5" />
                <span>Live</span>
              </button>
            </div>
          </div>

          <SectionTabBar
            items={[
              { id: 'workspaces', indexLabel: '01', label: `Workspaces (${state.workspaces.length + 1})` },
              { id: 'live', indexLabel: '02', label: 'Live Desktop' },
              { id: 'history', indexLabel: '03', label: `Auto-Save History (${state.autoSaveHistory.length})` },
            ]}
            activeId={workspaceTab}
            onSelect={(id) => {
              const next = id as 'workspaces' | 'live' | 'history'
              setWorkspaceTab(next)
              if (next === 'live' && !liveSnapshot) {
                void handleRefreshLive()
              }
            }}
            surface="light"
          />

          <div className="grid grid-cols-1 gap-5 lg:grid-cols-12">
            {/* Left selector list */}
            {workspaceTab !== 'live' && (
              <div className="space-y-2 rounded-xl border border-[#DCE4E2] bg-[#EDF2F1] p-3 lg:col-span-4">
                {workspaceTab === 'workspaces' && (
                  <>
                    <button
                      type="button"
                      onClick={() => setSelectedWorkspaceId('latest')}
                      className={`flex w-full cursor-pointer items-center justify-between rounded-lg px-3.5 py-2.5 text-left text-xs font-medium transition-colors ${
                        selectedWorkspaceId === 'latest'
                          ? 'bg-[#0F1715] text-white'
                          : 'bg-white text-[#0F1715] hover:bg-white/80'
                      }`}
                    >
                      <span>{state.hasPendingRestore ? 'Pre-Restart Session Ready' : 'Latest Auto-Save'}</span>
                      <span className="text-[10px] text-[#00E5A0]">AUTO</span>
                    </button>

                    {state.workspaces.map((ws) => (
                      <div
                        key={ws.id}
                        className={`flex items-center justify-between rounded-lg px-3.5 py-2.5 text-xs font-medium transition-colors ${
                          selectedWorkspaceId === ws.id
                            ? 'bg-[#0F1715] text-white'
                            : 'bg-white text-[#0F1715]'
                        }`}
                      >
                        <button
                          type="button"
                          onClick={() => setSelectedWorkspaceId(ws.id)}
                          className="flex-1 cursor-pointer truncate text-left"
                        >
                          {ws.name}
                        </button>
                        <button
                          type="button"
                          onClick={() => void handleDeleteWorkspace(ws.id)}
                          aria-label={`Delete ${ws.name}`}
                          className="ml-2 cursor-pointer text-[#52605C] hover:text-red-500"
                        >
                          <Trash2 className="h-3.5 w-3.5" />
                        </button>
                      </div>
                    ))}
                  </>
                )}

                {workspaceTab === 'history' &&
                  state.autoSaveHistory.map((h, i) => (
                    <button
                      key={h.id}
                      type="button"
                      onClick={() => setSelectedWorkspaceId(h.id)}
                      className={`flex w-full cursor-pointer items-center justify-between rounded-lg px-3.5 py-2.5 text-left text-xs font-medium ${
                        (selectedWorkspaceId === h.id || (i === 0 && !state.autoSaveHistory.some((x) => x.id === selectedWorkspaceId)))
                          ? 'bg-[#0F1715] text-white'
                          : 'bg-white text-[#0F1715]'
                      }`}
                    >
                      <span>{new Date(h.snapshot.capturedAtUtc).toLocaleTimeString()}</span>
                      <span className="text-[11px] opacity-70">{h.snapshot.windows.length} apps</span>
                    </button>
                  ))}
              </div>
            )}

            {/* Right Session Preview Card */}
            <div
              className={`rounded-xl border border-[#DCE4E2] bg-white p-5 ${
                workspaceTab === 'live' ? 'lg:col-span-12' : 'lg:col-span-8'
              }`}
            >
              <div className="mb-4 flex items-center justify-between border-b border-[#DCE4E2] pb-3">
                <div>
                  <h3 className="text-sm font-semibold text-[#0F1715]">{selectedSessionSnapshot.title}</h3>
                  {selectedSessionSnapshot.snapshot && (
                    <p className="text-xs text-[#52605C]">
                      {selectedSessionSnapshot.snapshot.windows.length} app(s) ·{' '}
                      {selectedSessionSnapshot.snapshot.explorerWindows.length} folder(s) ·{' '}
                      {selectedSessionSnapshot.snapshot.browsers?.reduce((acc, b) => acc + b.windows.length, 0) ?? 0} browser window(s)
                    </p>
                  )}
                </div>

                {selectedSessionSnapshot.snapshot && (
                  <button
                    type="button"
                    disabled={busy}
                    onClick={handleRestoreSelectedSession}
                    className="inline-flex h-9 cursor-pointer items-center gap-2 rounded-lg bg-[#00E5A0] px-4 text-xs font-semibold text-[#0A0F0D] hover:bg-[#00CC8E] disabled:opacity-50"
                  >
                    <RotateCcw className="h-3.5 w-3.5" />
                    <span>Restore Session</span>
                  </button>
                )}
              </div>

              {!selectedSessionSnapshot.snapshot ? (
                <div className="rounded-lg border border-dashed border-[#DCE4E2] bg-[#F8FAFA] p-8 text-center text-xs text-[#52605C]">
                  No snapshot captured for this slot yet.
                </div>
              ) : (
                <div className="grid grid-cols-1 gap-3 md:grid-cols-2">
                  {selectedSessionSnapshot.snapshot.windows.map((w, idx) => (
                    <div
                      key={`${w.executablePath}-${idx}`}
                      className="flex items-start gap-2.5 rounded-lg border border-[#DCE4E2] bg-[#F8FAFA] p-3 text-xs"
                    >
                      <Monitor className="mt-0.5 h-4 w-4 shrink-0 text-[#00AA78]" />
                      <div className="min-w-0">
                        <p className="truncate font-semibold text-[#0F1715]">
                          {w.windowTitle || w.executablePath.split('\\').pop()}
                        </p>
                        <p className="truncate text-[11px] text-[#52605C]">{w.arguments || w.executablePath}</p>
                      </div>
                    </div>
                  ))}
                  {selectedSessionSnapshot.snapshot.explorerWindows.map((ex, idx) => (
                    <div
                      key={`${ex.folderPath}-${idx}`}
                      className="flex items-start gap-2.5 rounded-lg border border-[#DCE4E2] bg-[#F8FAFA] p-3 text-xs"
                    >
                      <Folder className="mt-0.5 h-4 w-4 shrink-0 text-[#00AA78]" />
                      <div className="min-w-0">
                        <p className="truncate font-semibold text-[#0F1715]">Explorer</p>
                        <p className="truncate text-[11px] text-[#52605C]">{ex.folderPath}</p>
                      </div>
                    </div>
                  ))}
                  {selectedSessionSnapshot.snapshot.browsers?.flatMap((b) =>
                    b.windows.map((bw, wi) => (
                      <div
                        key={`${b.browser}-${wi}`}
                        className="flex items-start gap-2.5 rounded-lg border border-[#DCE4E2] bg-[#F8FAFA] p-3 text-xs"
                      >
                        <Globe className="mt-0.5 h-4 w-4 shrink-0 text-[#00AA78]" />
                        <div className="min-w-0">
                          <p className="truncate font-semibold capitalize text-[#0F1715]">
                            {b.browser} ({bw.tabs.length} tabs)
                          </p>
                          <p className="truncate text-[11px] text-[#52605C]">
                            {bw.tabs.find((t) => t.active)?.title || bw.tabs[0]?.url}
                          </p>
                        </div>
                      </div>
                    )),
                  )}
                </div>
              )}
            </div>
          </div>
        </div>
      </section>
    </div>
  )
}
