import type { ReactNode } from 'react'
import { ScrollStaggerGrid, ScrollStaggerItem } from '../animations/ScrollStaggerGrid'

export interface CapabilityCardItem {
  id: string
  icon: ReactNode
  title: string
  descriptionSlot?: ReactNode
}

export interface FeatureCapabilityGridProps {
  items: CapabilityCardItem[]
  variant?: 'light' | 'dark'
  className?: string
}

export function FeatureCapabilityGrid({
  items,
  variant = 'light',
  className = '',
}: FeatureCapabilityGridProps) {
  const isDark = variant === 'dark'

  return (
    <ScrollStaggerGrid
      className={`grid grid-cols-1 gap-4 sm:grid-cols-2 lg:grid-cols-4 ${className}`}
    >
      {items.map((item) => (
        <ScrollStaggerItem key={item.id}>
          <article
            className={`flex h-full flex-col justify-between rounded-xl border p-6 transition-colors ${
              isDark
                ? 'border-white/8 bg-[#121816] text-white hover:border-[#00E5A0]/50'
                : 'border-[#DCE4E2] bg-[#EDF2F1] text-[#0F1715] hover:border-[#00CC8E]'
            }`}
          >
            <div className="mb-8 inline-flex h-10 w-10 items-center justify-center rounded-lg border border-[#00E5A0]/30 bg-[#00E5A0]/10 text-[#00E5A0]">
              {item.icon}
            </div>

            <div className="space-y-1.5">
              <h3
                className={`text-sm font-semibold ${
                  isDark ? 'text-white' : 'text-[#0F1715]'
                }`}
              >
                {item.title}
              </h3>
              {item.descriptionSlot && (
                <div
                  className={`text-xs leading-relaxed ${
                    isDark ? 'text-[#94A39E]' : 'text-[#52605C]'
                  }`}
                >
                  {item.descriptionSlot}
                </div>
              )}
            </div>
          </article>
        </ScrollStaggerItem>
      ))}
    </ScrollStaggerGrid>
  )
}
