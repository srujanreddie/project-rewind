import type { ReactNode } from 'react'
import { SkewHeading } from '../animations/SkewHeading'

export interface EditorialBannerCardProps {
  eyebrow?: string
  heading: string
  descriptionSlot?: ReactNode
  rightSlot?: ReactNode
  className?: string
}

export function EditorialBannerCard({
  eyebrow,
  heading,
  descriptionSlot,
  rightSlot,
  className = '',
}: EditorialBannerCardProps) {
  return (
    <section
      className={`w-full rounded-2xl border border-[#1E2952]/12 bg-[#FFCE8A] px-7 py-7 text-[#1A1A1A] lg:px-9 lg:py-8 ${className}`}
    >
      <div className="flex flex-col gap-6 lg:flex-row lg:items-center lg:justify-between">
        <div className="min-w-0 flex-1 space-y-2.5">
          {eyebrow && (
            <p className="font-editorial text-[11px] text-[#1E2952]">
              {eyebrow}
            </p>
          )}
          <SkewHeading as="h1" className="text-xl leading-tight text-[#1E2952] lg:text-2xl">
            {heading}
          </SkewHeading>
          {descriptionSlot && (
            <div className="max-w-2xl text-sm leading-relaxed text-[#1E2952]/80">
              {descriptionSlot}
            </div>
          )}
        </div>

        {rightSlot && (
          <div className="shrink-0">
            {rightSlot}
          </div>
        )}
      </div>
    </section>
  )
}
