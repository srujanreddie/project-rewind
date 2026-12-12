import type { ReactNode } from 'react'
import { AnimatedCurveSvg, type CurveMilestoneNode } from '../animations/AnimatedCurveSvg'

export interface BentoStatCell {
  id: string
  icon: ReactNode
  valueSlot: string
  descriptionSlot?: string
}

export interface SplitBentoMetricCardProps {
  eyebrowSlot?: ReactNode
  heading: ReactNode
  introDescriptionSlot?: ReactNode
  ctaLabel?: string
  onCtaClick?: () => void
  stats: [BentoStatCell, BentoStatCell, BentoStatCell, BentoStatCell] | BentoStatCell[]
  curveNodes?: CurveMilestoneNode[]
  curveXAxisLabels?: string[]
  curveYAxisLabels?: string[]
  className?: string
}

export function SplitBentoMetricCard({
  eyebrowSlot,
  heading,
  introDescriptionSlot,
  ctaLabel = 'Action CTA',
  onCtaClick,
  stats,
  curveNodes,
  curveXAxisLabels,
  curveYAxisLabels,
  className = '',
}: SplitBentoMetricCardProps) {
  return (
    <section
      className={`overflow-hidden rounded-xl border border-[#DCE4E2] bg-[#F4F7F6] text-[#0F1715] ${className}`}
    >
      {/* Top Row: Intro/CTA Column Left + 2x2 Hairline KPI Grid Right */}
      <div className="grid grid-cols-1 border-b border-[#DCE4E2] lg:grid-cols-12">
        <div className="flex flex-col justify-between border-b border-[#DCE4E2] p-7 lg:col-span-5 lg:border-b-0 lg:border-r lg:p-9">
          <div className="space-y-4">
            {eyebrowSlot}
            <div className="text-2xl font-semibold tracking-tight text-[#0F1715] lg:text-3xl">
              {heading}
            </div>
            {introDescriptionSlot && (
              <div className="text-xs leading-relaxed text-[#52605C]">
                {introDescriptionSlot}
              </div>
            )}
          </div>

          <div className="mt-8">
            <button
              type="button"
              onClick={onCtaClick}
              className="inline-flex cursor-pointer items-center rounded-lg bg-[#00E5A0] px-4 py-2.5 text-xs font-semibold text-[#0A0F0D] transition-colors hover:bg-[#00CC8E]"
            >
              {ctaLabel}
            </button>
          </div>
        </div>

        <div className="grid grid-cols-1 sm:grid-cols-2 lg:col-span-7">
          {stats.slice(0, 4).map((stat, idx) => {
            const borderClasses = `${idx % 2 === 0 ? 'sm:border-r' : ''} ${
              idx < 2 ? 'border-b' : 'border-b sm:border-b-0'
            } last:border-b-0`

            return (
              <div
                key={stat.id}
                className={`flex flex-col justify-between border-[#DCE4E2] p-6 lg:p-7 ${borderClasses}`}
              >
                <div className="mb-6 inline-flex h-8 w-8 items-center justify-center rounded-lg border border-[#DCE4E2] bg-white text-[#00AA78]">
                  {stat.icon}
                </div>

                <div>
                  <p className="text-xl font-semibold tracking-tight tabular-nums text-[#0F1715] lg:text-2xl">
                    {stat.valueSlot}
                  </p>
                  {stat.descriptionSlot && (
                    <p className="mt-1 text-xs leading-relaxed text-[#52605C]">
                      {stat.descriptionSlot}
                    </p>
                  )}
                </div>
              </div>
            )
          })}
        </div>
      </div>

      {/* Bottom Row: Animated Progression Curve */}
      <div className="p-6 lg:p-8">
        <AnimatedCurveSvg
          nodes={curveNodes}
          xAxisLabels={curveXAxisLabels}
          yAxisLabels={curveYAxisLabels}
        />
      </div>
    </section>
  )
}
