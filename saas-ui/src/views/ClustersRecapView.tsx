import { useMemo, useState } from 'react'
import { Activity, Clock, Download, Globe, Layers, RotateCcw } from 'lucide-react'
import {
  invokeRewind,
  type AppBridgeState,
  type ContextClusterSummary,
  type DailyRecapReport,
  type RestoreSummary,
} from '../bridge/rewindBridge'
import type { CurveMilestoneNode } from '../components/animations'
import { AccentHeading, SectionEyebrow } from '../components/shell'
import { InteractiveProcessFlowchart, SplitBentoMetricCard, type ProcessNodeItem } from '../components/ui'

export interface ClustersRecapViewProps {
  state: AppBridgeState
  onStatus: (msg: string) => void
}

function formatDuration(ms: number): string {
  const totalSec = Math.max(0, Math.round(ms / 1000))
  const hours = Math.floor(totalSec / 3600)
  const mins = Math.floor((totalSec % 3600) / 60)
  if (hours > 0) return `${hours}h ${mins}m`
  if (mins > 0) return `${mins}m`
  return `${totalSec}s`
}

export function ClustersRecapView({ state, onStatus }: ClustersRecapViewProps) {
  const [recap, setRecap] = useState<DailyRecapReport>(state.todayRecap)
  const [recapDate, setRecapDate] = useState<string>(state.todayRecap.date)

  const handleLoadRecap = async (date: string) => {
    setRecapDate(date)
    const next = await invokeRewind<DailyRecapReport>('getDailyRecap', { date })
    setRecap(next)
  }

  const handleExport = async (format: 'markdown' | 'json') => {
    const res = await invokeRewind<{ savedPath?: string | null }>('exportRecall', {
      startDate: recapDate,
      endDate: recapDate,
      format,
      scope: 'daterange',
    })
    onStatus(res.savedPath ? `Exported ${format.toUpperCase()} to ${res.savedPath}` : 'Export cancelled.')
  }

  const handleRestoreCluster = async (clusterId: number) => {
    const summary = await invokeRewind<RestoreSummary>('restoreCluster', {
      clusterId,
      layoutPreset: state.settings.layoutPreset,
    })
    onStatus(
      summary.errorMessage ??
        `Restored ${summary.appsRestored} app(s) and ${summary.browserWindowsRestored} browser window(s).`,
    )
  }

  const curveNodes: CurveMilestoneNode[] = useMemo(() => {
    const src = recap.clusters.slice(0, 4)
    if (src.length === 0) {
      return [
        { id: 'c0', x: 90, y: 155, label: 'No activity' },
        { id: 'c1', x: 630, y: 155, label: 'Idle' },
      ]
    }

    const maxDwell = Math.max(1, ...src.map((c) => c.totalDwellMs))
    return src.map((cluster, idx) => {
      const x = src.length === 1 ? 360 : 80 + (idx * 560) / (src.length - 1)
      const ratio = cluster.totalDwellMs / maxDwell
      const y = Math.round(150 - ratio * 105)
      return {
        id: String(cluster.id),
        x,
        y,
        label: cluster.label.length > 20 ? `${cluster.label.slice(0, 20)}...` : cluster.label,
      }
    })
  }, [recap.clusters])

  const flowNodes: ProcessNodeItem[] = useMemo(() => {
    const list = state.clusters.slice(0, 4)
    if (list.length === 0) {
      return [
        {
          id: 'empty-cluster',
          stepLabel: 'No Clusters Yet',
          tier: 0,
          icon: <Layers className="h-4 w-4" />,
          detailSlot: 'Context clusters appear automatically as you switch between editors and research tabs.',
        },
      ]
    }

    return list.map((cluster: ContextClusterSummary, idx) => ({
      id: String(cluster.id),
      stepLabel: cluster.primaryApp.replace('.exe', ''),
      tier: (idx % 4) as 0 | 1 | 2 | 3,
      icon: <Layers className="h-4 w-4" />,
      detailSlot: (
        <div className="flex flex-wrap items-center justify-between gap-4">
          <div>
            <p className="font-semibold text-white">{cluster.label}</p>
            <p className="mt-1 text-xs text-[#94A39E]">
              {cluster.snapshotCount} snapshot(s) · {cluster.linkedTabCount} linked tab(s) ·{' '}
              {formatDuration(cluster.totalDwellMs)}
            </p>
          </div>
          <button
            type="button"
            onClick={() => void handleRestoreCluster(cluster.id)}
            className="inline-flex cursor-pointer items-center gap-1.5 rounded-lg bg-[#00E5A0] px-3.5 py-2 text-xs font-semibold text-[#0A0F0D] hover:bg-[#00CC8E]"
          >
            <RotateCcw className="h-3.5 w-3.5" />
            <span>Restore Cluster</span>
          </button>
        </div>
      ),
    }))
  }, [state.clusters, state.settings.layoutPreset])

  return (
    <div>
      {/* Light Bento Recap Section */}
      <section className="border-b border-[#DCE4E2] bg-[#F8FAFA] py-10 text-[#0F1715]">
        <div className="mx-auto max-w-7xl space-y-6 px-5 lg:px-8">
          <div className="flex flex-wrap items-center justify-between gap-4">
            <div className="flex items-center gap-3">
              <label className="text-xs font-medium text-[#52605C]">Recap Date</label>
              <input
                type="date"
                value={recapDate}
                onChange={(e) => e.target.value && void handleLoadRecap(e.target.value)}
                className="h-9 rounded-lg border border-[#DCE4E2] bg-white px-3 text-xs text-[#0F1715]"
              />
            </div>

            <div className="flex items-center gap-2">
              <button
                type="button"
                onClick={() => void handleExport('markdown')}
                className="inline-flex h-9 cursor-pointer items-center gap-1.5 rounded-lg border border-[#DCE4E2] bg-white px-3.5 text-xs font-medium text-[#0F1715] hover:border-[#00CC8E]"
              >
                <Download className="h-3.5 w-3.5" />
                <span>Export Markdown</span>
              </button>
              <button
                type="button"
                onClick={() => void handleExport('json')}
                className="inline-flex h-9 cursor-pointer items-center gap-1.5 rounded-lg border border-[#DCE4E2] bg-white px-3.5 text-xs font-medium text-[#0F1715] hover:border-[#00CC8E]"
              >
                <Download className="h-3.5 w-3.5" />
                <span>Export JSON v2</span>
              </button>
            </div>
          </div>

          <SplitBentoMetricCard
            eyebrowSlot={<SectionEyebrow index="03" label="Daily Recap Analytics" surface="light" />}
            heading={
              <AccentHeading
                as="h1"
                surface="light"
                className="text-2xl lg:text-3xl"
                segments={[
                  { text: 'Workflow ' },
                  { text: 'focus & cluster', accent: true },
                  { text: ' recap' },
                ]}
              />
            }
            introDescriptionSlot={`Local summary cached in SQLite for ${recap.date} with top apps, domains, and clusters.`}
            ctaLabel="Refresh Recap"
            onCtaClick={() => void handleLoadRecap(recapDate)}
            curveNodes={curveNodes}
            curveXAxisLabels={recap.clusters.slice(0, 4).map((c) => c.primaryApp.replace('.exe', ''))}
            curveYAxisLabels={['Peak', 'Mid', '0m']}
            stats={[
              {
                id: 'r1',
                icon: <Clock className="h-4 w-4" />,
                valueSlot: formatDuration(recap.totalActiveMs),
                descriptionSlot: 'Total active desktop & browser dwell time',
              },
              {
                id: 'r2',
                icon: <Layers className="h-4 w-4" />,
                valueSlot: String(recap.clusters.length),
                descriptionSlot: 'Automatic co-occurrence context clusters',
              },
              {
                id: 'r3',
                icon: <Globe className="h-4 w-4" />,
                valueSlot: String(recap.topDomains.length),
                descriptionSlot: 'Distinct normalized domains tracked',
              },
              {
                id: 'r4',
                icon: <Activity className="h-4 w-4" />,
                valueSlot: String(recap.pinnedMoments.length),
                descriptionSlot: 'Pinned workflow moments saved',
              },
            ]}
          />
        </div>
      </section>

      {/* Dark Context Cluster Interactive Flowchart */}
      <section className="bg-obsidian-grid py-12">
        <div className="mx-auto max-w-7xl space-y-10 px-5 lg:px-8">
          <div className="text-center">
            <SectionEyebrow index="04" label="Context Cluster Graph" surface="dark" />
            <AccentHeading
              as="h2"
              surface="dark"
              className="mt-2 text-2xl lg:text-3xl"
              segments={[
                { text: 'Recent ' },
                { text: 'context clusters', accent: true },
              ]}
            />
          </div>

          <InteractiveProcessFlowchart nodes={flowNodes} />
        </div>
      </section>
    </div>
  )
}
