import { useState, type ReactNode } from 'react'
import { ArrowLeft, ArrowRight } from 'lucide-react'
import { TabTransition } from '../animations/TabTransition'
import { CategoryBadgePill, MediaSlot, MintActionLink, type BadgeTone } from './Primitives'

export interface EditorialCardSlot {
  id: string
  categoryLabel: string
  categoryTone?: BadgeTone
  title: string
  metaSlot?: string
  mediaSlot?: ReactNode
  actionLabel?: string
  onActionClick?: () => void
}

export interface EditorialPageSlide {
  id: string
  featured: EditorialCardSlot
  secondary: [EditorialCardSlot, EditorialCardSlot, EditorialCardSlot] | EditorialCardSlot[]
}

export interface AsymmetricEditorialGridProps {
  slides: EditorialPageSlide[]
  surface?: 'dark' | 'light'
  className?: string
}

export function AsymmetricEditorialGrid({
  slides,
  surface = 'dark',
  className = '',
}: AsymmetricEditorialGridProps) {
  const [pageIdx, setPageIdx] = useState(0)
  const [direction, setDirection] = useState<1 | -1>(1)

  if (slides.length === 0) return null

  const currentSlide = slides[Math.min(pageIdx, slides.length - 1)]

  const goTo = (nextIdx: number) => {
    const bounded = (nextIdx + slides.length) % slides.length
    setDirection(nextIdx >= pageIdx ? 1 : -1)
    setPageIdx(bounded)
  }

  return (
    <div className={`w-full ${className}`}>
      <TabTransition transitionKey={currentSlide.id} direction={direction}>
        <div className="grid grid-cols-1 gap-4 lg:grid-cols-12">
          {/* Left: Tall Featured Card (Light #F4F7F6 high-contrast block) */}
          <article className="flex flex-col justify-between rounded-xl border border-[#DCE4E2] bg-[#F4F7F6] p-4 text-[#0F1715] lg:col-span-6">
            <div>
              <MediaSlot
                media={currentSlide.featured.mediaSlot}
                label="Featured Media Slot"
                surface="light"
                aspectClassName="aspect-16/10"
                className="mb-4"
              />
              <CategoryBadgePill
                label={currentSlide.featured.categoryLabel}
                tone={currentSlide.featured.categoryTone ?? 'neutral'}
                surface="light"
              />
              <h3 className="mt-3 text-lg font-semibold leading-snug text-[#0F1715]">
                {currentSlide.featured.title}
              </h3>
              {currentSlide.featured.metaSlot && (
                <p className="mt-1.5 text-xs text-[#52605C]">
                  {currentSlide.featured.metaSlot}
                </p>
              )}
            </div>

            <div className="mt-5 pt-2">
              <MintActionLink
                label={currentSlide.featured.actionLabel ?? 'Action'}
                onClick={currentSlide.featured.onActionClick}
                surface="light"
              />
            </div>
          </article>

          {/* Right: 3 Stacked Compact Horizontal Cards */}
          <div className="flex flex-col gap-4 lg:col-span-6">
            {currentSlide.secondary.slice(0, 3).map((item) => (
              <article
                key={item.id}
                className="grid flex-1 grid-cols-1 gap-4 rounded-xl border border-[#DCE4E2] bg-[#F4F7F6] p-3.5 text-[#0F1715] sm:grid-cols-[168px_1fr]"
              >
                <MediaSlot
                  media={item.mediaSlot}
                  label="Thumb"
                  surface="light"
                  aspectClassName="aspect-4/3 h-full w-full"
                />

                <div className="flex flex-col justify-between py-0.5">
                  <div>
                    <CategoryBadgePill
                      label={item.categoryLabel}
                      tone={item.categoryTone ?? 'neutral'}
                      surface="light"
                    />
                    <h4 className="mt-2 text-sm font-semibold leading-snug text-[#0F1715]">
                      {item.title}
                    </h4>
                    {item.metaSlot && (
                      <p className="mt-1 text-xs text-[#52605C]">{item.metaSlot}</p>
                    )}
                  </div>

                  <div className="mt-3">
                    <MintActionLink
                      label={item.actionLabel ?? 'Action'}
                      onClick={item.onActionClick}
                      surface="light"
                    />
                  </div>
                </div>
              </article>
            ))}
          </div>
        </div>
      </TabTransition>

      {/* Bottom Carousel Progress Dots & Controls */}
      <div className="mt-5 flex items-center justify-between">
        <div className="flex items-center gap-2" role="tablist" aria-label="Slide selector">
          {slides.map((slide, idx) => {
            const active = idx === pageIdx
            return (
              <button
                key={slide.id}
                type="button"
                aria-label={`Go to slide ${idx + 1}`}
                aria-selected={active}
                onClick={() => goTo(idx)}
                className={`h-1.5 cursor-pointer rounded-full transition-all ${
                  active
                    ? 'w-6 bg-[#00E5A0]'
                    : surface === 'dark'
                      ? 'w-2 bg-white/20 hover:bg-white/40'
                      : 'w-2 bg-[#0F1715]/20 hover:bg-[#0F1715]/40'
                }`}
              />
            )
          })}
        </div>

        <div className="flex items-center gap-2">
          <button
            type="button"
            onClick={() => goTo(pageIdx - 1)}
            aria-label="Previous slide"
            className={`inline-flex h-8 w-8 cursor-pointer items-center justify-center rounded-lg border transition-colors ${
              surface === 'dark'
                ? 'border-white/12 bg-[#121816] text-white hover:border-[#00E5A0]/50'
                : 'border-[#DCE4E2] bg-white text-[#0F1715] hover:border-[#0F1715]/40'
            }`}
          >
            <ArrowLeft className="h-4 w-4" />
          </button>
          <button
            type="button"
            onClick={() => goTo(pageIdx + 1)}
            aria-label="Next slide"
            className={`inline-flex h-8 w-8 cursor-pointer items-center justify-center rounded-lg border transition-colors ${
              surface === 'dark'
                ? 'border-white/12 bg-[#121816] text-white hover:border-[#00E5A0]/50'
                : 'border-[#DCE4E2] bg-white text-[#0F1715] hover:border-[#0F1715]/40'
            }`}
          >
            <ArrowRight className="h-4 w-4" />
          </button>
        </div>
      </div>
    </div>
  )
}
