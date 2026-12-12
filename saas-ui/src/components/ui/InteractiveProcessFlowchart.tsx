import { useState, type ReactNode } from 'react'
import { ArrowLeft, ArrowRight } from 'lucide-react'
import { TabTransition } from '../animations/TabTransition'

export interface ProcessNodeItem {
  id: string
  stepLabel: string
  tier: 0 | 1 | 2 | 3
  icon?: ReactNode
  detailSlot: ReactNode
}

export interface InteractiveProcessFlowchartProps {
  nodes: ProcessNodeItem[]
  defaultActiveId?: string
  className?: string
}

export function InteractiveProcessFlowchart({
  nodes,
  defaultActiveId,
  className = '',
}: InteractiveProcessFlowchartProps) {
  const [activeId, setActiveId] = useState<string>(defaultActiveId ?? nodes[0]?.id ?? '')
  const [direction, setDirection] = useState<1 | -1>(1)

  const activeIdx = Math.max(0, nodes.findIndex((n) => n.id === activeId))
  const activeNode = nodes[activeIdx] ?? nodes[0]

  if (!activeNode) return null

  const selectIndex = (nextIdx: number) => {
    const bounded = (nextIdx + nodes.length) % nodes.length
    setDirection(nextIdx >= activeIdx ? 1 : -1)
    setActiveId(nodes[bounded].id)
  }

  return (
    <div className={`w-full ${className}`}>
      {/* Top Pager + Floating Detail Card */}
      <div className="mx-auto max-w-xl">
        <div className="mb-4 flex items-center justify-center gap-3">
          <button
            type="button"
            onClick={() => selectIndex(activeIdx - 1)}
            aria-label="Previous step"
            className="inline-flex h-8 w-8 cursor-pointer items-center justify-center rounded-lg border border-white/12 bg-[#121816] text-white transition-colors hover:border-[#00E5A0]/50"
          >
            <ArrowLeft className="h-4 w-4" />
          </button>
          <span className="text-xs font-medium tabular-nums text-[#94A39E]">
            {activeIdx + 1}-{nodes.length}
          </span>
          <button
            type="button"
            onClick={() => selectIndex(activeIdx + 1)}
            aria-label="Next step"
            className="inline-flex h-8 w-8 cursor-pointer items-center justify-center rounded-lg border border-white/12 bg-[#121816] text-white transition-colors hover:border-[#00E5A0]/50"
          >
            <ArrowRight className="h-4 w-4" />
          </button>
        </div>

        <div className="relative rounded-xl border border-white/10 bg-[#121816] p-6">
          {/* Subtle Emerald Top Glow */}
          <div
            aria-hidden="true"
            className="pointer-events-none absolute inset-x-10 top-0 h-px bg-gradient-to-r from-transparent via-[#00E5A0]/70 to-transparent"
          />

          <TabTransition transitionKey={activeNode.id} direction={direction}>
            <div className="space-y-4">
              {activeNode.icon && (
                <div className="inline-flex h-9 w-9 items-center justify-center rounded-lg border border-[#00E5A0]/30 bg-[#00E5A0]/10 text-[#00E5A0]">
                  {activeNode.icon}
                </div>
              )}
              <div className="text-sm leading-relaxed text-[#94A39E]">
                {activeNode.detailSlot}
              </div>
            </div>
          </TabTransition>
        </div>

        {/* Connector Hairline Down to V-Model Node Grid */}
        <div aria-hidden="true" className="mx-auto h-7 w-px bg-gradient-to-b from-[#00E5A0]/70 to-white/15" />
      </div>

      {/* V-Model Stepped Trapezoidal Node Diagram */}
      <div className="relative mx-auto max-w-4xl">
        {/* Horizontal Connecting Hairline Behind Tier 0 */}
        <div
          aria-hidden="true"
          className="pointer-events-none absolute inset-x-12 top-5 hidden h-px bg-white/10 md:block"
        />

        <div className="grid grid-cols-1 gap-2.5 md:grid-cols-4">
          {nodes.map((node, idx) => {
            const isActive = node.id === activeNode.id
            const offsetClasses =
              node.tier === 1
                ? 'md:mt-10'
                : node.tier === 2
                  ? 'md:mt-20'
                  : node.tier === 3
                    ? 'md:mt-30'
                    : ''

            return (
              <div key={node.id} className={`flex flex-col items-center ${offsetClasses}`}>
                <div
                  className={`w-full rounded-lg p-[1px] transition-all ${
                    isActive
                      ? 'bg-[#00E5A0] shadow-[0_0_24px_rgba(0,229,160,0.22)]'
                      : 'bg-white/12 hover:bg-white/25'
                  }`}
                >
                  <button
                    type="button"
                    onClick={() => selectIndex(idx)}
                    aria-pressed={isActive}
                    className={`trapezoid-node relative flex w-full cursor-pointer items-center justify-center px-5 py-3.5 text-center text-xs font-medium transition-colors ${
                      isActive
                        ? 'bg-[#121816] text-white'
                        : 'bg-[#0A0F0D] text-[#94A39E] hover:bg-[#121816] hover:text-white'
                    }`}
                  >
                    <span className="truncate">{node.stepLabel}</span>
                  </button>
                </div>
              </div>
            )
          })}
        </div>
      </div>
    </div>
  )
}
