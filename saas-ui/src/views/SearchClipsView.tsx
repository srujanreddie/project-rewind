import { useEffect, useMemo, useState } from 'react'
import { Bookmark, Clipboard, Search } from 'lucide-react'
import { invokeRewind, type RecallSearchHit, type RestoreSummary } from '../bridge/rewindBridge'
import { AccentHeading, SectionEyebrow } from '../components/shell'
import { CategoryBadgePill, MintActionLink } from '../components/ui'

export interface SearchClipsViewProps {
  onJumpToSnapshot: (snapshotId: number, timestampUtcMs: number) => void
  onStatus: (msg: string) => void
}

export function SearchClipsView({ onJumpToSnapshot, onStatus }: SearchClipsViewProps) {
  const [query, setQuery] = useState('')
  const [pinnedOnly, setPinnedOnly] = useState(false)
  const [clipboardOnly, setClipboardOnly] = useState(false)
  const [kindFilter, setKindFilter] = useState<'all' | 'error' | 'command' | 'pinned'>('all')
  const [hits, setHits] = useState<RecallSearchHit[]>([])
  const [loading, setLoading] = useState(false)

  const runSearch = async (q = query, p = pinnedOnly, c = clipboardOnly) => {
    setLoading(true)
    try {
      const results = await invokeRewind<RecallSearchHit[]>('searchRecall', {
        query: q,
        pinnedOnly: p,
        clipboardOnly: c,
        limit: 100,
      })
      setHits(results)
      onStatus(`Found ${results.length} matching recall moment(s).`)
    } finally {
      setLoading(false)
    }
  }

  useEffect(() => {
    void runSearch('', false, false)
  }, [])

  const filteredHits = useMemo(() => {
    if (kindFilter === 'all') return hits
    if (kindFilter === 'pinned') return hits.filter((h) => h.isPinned)
    if (kindFilter === 'error') return hits.filter((h) => h.snippet.startsWith('[Error]'))
    if (kindFilter === 'command') return hits.filter((h) => h.snippet.startsWith('[Command]'))
    return hits
  }, [hits, kindFilter])

  const handleRestoreHit = async (snapshotId: number) => {
    const summary = await invokeRewind<RestoreSummary>('restoreRecallSnapshot', { snapshotId })
    onStatus(
      summary.errorMessage ??
        `Restored ${summary.appsRestored} app(s), ${summary.browserWindowsRestored} browser window(s).`,
    )
  }

  return (
    <section className="bg-obsidian-grid min-h-[calc(100vh-4rem)] py-10">
      <div className="mx-auto max-w-7xl space-y-8 px-5 lg:px-8">
        <div>
          <SectionEyebrow index="02" label="Natural Language & FTS5 Recall" surface="dark" />
          <AccentHeading
            as="h1"
            surface="dark"
            className="mt-2 text-2xl lg:text-3xl"
            segments={[
              { text: 'Search ' },
              { text: 'workflow & clipboard', accent: true },
              { text: ' history' },
            ]}
          />
          <p className="mt-1.5 text-xs text-[#94A39E]">
            Supports queries like <code className="text-[#00E5A0]">clip:sqlite error</code>,{' '}
            <code className="text-[#00E5A0]">Tuesday afternoon PDF</code>,{' '}
            <code className="text-[#00E5A0]">is:pinned</code>, and typo-tolerant matching.
          </p>
        </div>

        {/* Search Input Bar */}
        <div className="flex flex-wrap items-center gap-2.5">
          <div className="relative min-w-[260px] flex-1">
            <Search className="pointer-events-none absolute left-3.5 top-1/2 h-4 w-4 -translate-y-1/2 text-[#94A39E]" />
            <input
              type="search"
              value={query}
              onChange={(e) => setQuery(e.target.value)}
              onKeyDown={(e) => e.key === 'Enter' && void runSearch()}
              placeholder="Search recall (e.g. clip:sqlite error, yesterday morning github)..."
              className="h-10 w-full rounded-lg border border-white/12 bg-[#121816] pl-10 pr-4 text-xs text-white placeholder:text-[#94A39E]/70"
            />
          </div>

          <button
            type="button"
            onClick={() => {
              const next = !pinnedOnly
              setPinnedOnly(next)
              void runSearch(query, next, clipboardOnly)
            }}
            className={`inline-flex h-10 cursor-pointer items-center gap-1.5 rounded-lg border px-3.5 text-xs font-medium transition-colors ${
              pinnedOnly
                ? 'border-[#00E5A0] bg-[#00E5A0] text-[#0A0F0D]'
                : 'border-white/12 bg-[#121816] text-white hover:border-[#00E5A0]/50'
            }`}
          >
            <Bookmark className="h-3.5 w-3.5" />
            <span>Pinned</span>
          </button>

          <button
            type="button"
            onClick={() => {
              const next = !clipboardOnly
              setClipboardOnly(next)
              void runSearch(query, pinnedOnly, next)
            }}
            className={`inline-flex h-10 cursor-pointer items-center gap-1.5 rounded-lg border px-3.5 text-xs font-medium transition-colors ${
              clipboardOnly
                ? 'border-[#00E5A0] bg-[#00E5A0] text-[#0A0F0D]'
                : 'border-white/12 bg-[#121816] text-white hover:border-[#00E5A0]/50'
            }`}
          >
            <Clipboard className="h-3.5 w-3.5" />
            <span>Clips Only</span>
          </button>

          <button
            type="button"
            onClick={() => void runSearch()}
            className="inline-flex h-10 cursor-pointer items-center rounded-lg bg-[#00E5A0] px-5 text-xs font-semibold text-[#0A0F0D] hover:bg-[#00CC8E]"
          >
            {loading ? 'Searching...' : 'Search'}
          </button>
        </div>

        {/* 2-Column Filter + Dark Cards */}
        <div className="grid grid-cols-1 gap-5 lg:grid-cols-[220px_1fr]">
          <aside className="h-fit rounded-xl border border-white/8 bg-[#121816] p-4">
            <p className="mb-3 border-b border-white/8 pb-2.5 text-xs font-medium text-white">
              Result Type
            </p>
            <div className="space-y-1.5">
              {(
                [
                  ['all', 'All Results'],
                  ['error', 'Clipboard Errors'],
                  ['command', 'Clipboard Commands'],
                  ['pinned', 'Pinned Moments'],
                ] as const
              ).map(([id, label]) => (
                <button
                  key={id}
                  type="button"
                  onClick={() => setKindFilter(id)}
                  className={`block w-full cursor-pointer rounded-lg px-3 py-2 text-left text-xs transition-colors ${
                    kindFilter === id
                      ? 'bg-[#00E5A0]/15 font-semibold text-[#00E5A0]'
                      : 'text-[#94A39E] hover:bg-white/5 hover:text-white'
                  }`}
                >
                  {label}
                </button>
              ))}
            </div>
          </aside>

          {filteredHits.length === 0 ? (
            <div className="flex min-h-[260px] flex-col items-center justify-center rounded-xl border border-dashed border-white/12 bg-[#121816]/60 p-8 text-center">
              <p className="text-sm font-medium text-white">No matching moments found</p>
              <p className="mt-1 text-xs text-[#94A39E]">
                Try clearing filters or running an unfiltered search query.
              </p>
            </div>
          ) : (
            <div className="grid grid-cols-1 gap-4 md:grid-cols-2 xl:grid-cols-3">
              {filteredHits.map((hit) => (
                <article
                  key={hit.snapshotId}
                  className="flex flex-col justify-between rounded-xl border border-white/8 bg-[#121816] p-4 transition-colors hover:border-[#00E5A0]/50"
                >
                  <div>
                    <div className="mb-2.5 flex items-center justify-between gap-2">
                      <CategoryBadgePill
                        label={hit.activeAppName}
                        tone={hit.isPinned ? 'emerald' : 'neutral'}
                        surface="dark"
                      />
                      <span className="text-[11px] tabular-nums text-[#94A39E]">
                        {new Date(hit.timestampUtcMs).toLocaleString([], {
                          month: 'short',
                          day: 'numeric',
                          hour: '2-digit',
                          minute: '2-digit',
                        })}
                      </span>
                    </div>

                    <h3 className="line-clamp-2 text-sm font-medium text-white">
                      {hit.snippet}
                    </h3>
                    <p className="mt-1.5 truncate text-[11px] text-[#94A39E]">
                      {hit.matchedUrl || hit.activeWindowTitle}
                    </p>
                  </div>

                  <div className="mt-4 flex items-center justify-between border-t border-white/8 pt-3">
                    <MintActionLink
                      label="Jump to Timeline"
                      onClick={() => onJumpToSnapshot(hit.snapshotId, hit.timestampUtcMs)}
                      surface="dark"
                    />
                    <button
                      type="button"
                      onClick={() => void handleRestoreHit(hit.snapshotId)}
                      className="cursor-pointer rounded-md border border-white/12 px-2.5 py-1 text-[11px] text-white hover:border-[#00E5A0] hover:text-[#00E5A0]"
                    >
                      Restore
                    </button>
                  </div>
                </article>
              ))}
            </div>
          )}
        </div>
      </div>
    </section>
  )
}
