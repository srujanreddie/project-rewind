import { useState } from 'react'
import { Check } from 'lucide-react'
import { TabTransition } from '../animations/TabTransition'

export interface PlanOptionToggle {
  id: 'a' | 'b'
  label: string
  promoBadge?: string
}

export interface PlanTierCardItem {
  id: string
  name: string
  summarySlot?: string
  priceOptionA: string
  priceOptionB: string
  priceSubtextSlot?: string
  featuredBadge?: string
  ctaLabel?: string
  onCtaClick?: (billingOption: 'a' | 'b') => void
  featureHeading?: string
  featureSlots: string[]
}

export interface PlanSwitcherProps {
  options?: [PlanOptionToggle, PlanOptionToggle]
  plans: PlanTierCardItem[]
  className?: string
}

export function PlanSwitcher({
  options = [
    { id: 'a', label: 'Option A' },
    { id: 'b', label: 'Option B', promoBadge: 'PROMO SLOT' },
  ],
  plans,
  className = '',
}: PlanSwitcherProps) {
  const [selectedOption, setSelectedOption] = useState<'a' | 'b'>('a')

  return (
    <div className={`w-full ${className}`}>
      {/* Segmented Toggle Pill */}
      <div className="mb-8 flex justify-center">
        <div
          role="radiogroup"
          aria-label="Billing option switcher"
          className="inline-flex items-center gap-1 rounded-xl border border-white/10 bg-[#121816] p-1"
        >
          {options.map((opt) => {
            const active = selectedOption === opt.id
            return (
              <button
                key={opt.id}
                type="button"
                role="radio"
                aria-checked={active}
                onClick={() => setSelectedOption(opt.id)}
                className={`inline-flex cursor-pointer items-center gap-2 rounded-lg px-4 py-2 text-xs font-medium transition-colors ${
                  active
                    ? 'bg-[#F4F7F6] text-[#0F1715]'
                    : 'text-[#94A39E] hover:text-white'
                }`}
              >
                <span>{opt.label}</span>
                {opt.promoBadge && (
                  <span className="rounded-md bg-[#00E5A0] px-2 py-0.5 text-[10px] font-bold uppercase tracking-wider text-[#0A0F0D]">
                    {opt.promoBadge}
                  </span>
                )}
              </button>
            )
          })}
        </div>
      </div>

      {/* Vertical Plan Cards */}
      <div className="grid grid-cols-1 gap-5 md:grid-cols-3">
        {plans.map((plan) => {
          const isFeatured = Boolean(plan.featuredBadge)
          const displayedPrice =
            selectedOption === 'a' ? plan.priceOptionA : plan.priceOptionB

          return (
            <article
              key={plan.id}
              className={`flex flex-col overflow-hidden rounded-xl border bg-[#EDF2F1] text-[#0F1715] transition-colors ${
                isFeatured
                  ? 'border-[#00E5A0]'
                  : 'border-[#DCE4E2]'
              }`}
            >
              {/* Solid Emerald Featured Bar or Spacer */}
              {isFeatured ? (
                <div className="bg-[#00E5A0] px-4 py-1.5 text-center text-[10px] font-bold uppercase tracking-widest text-[#0A0F0D]">
                  {plan.featuredBadge}
                </div>
              ) : (
                <div className="h-[26px] border-b border-[#DCE4E2]/60 bg-[#F8FAFA]" />
              )}

              <div className="flex flex-1 flex-col p-6">
                <div>
                  <h3 className="text-lg font-semibold text-[#0F1715]">{plan.name}</h3>
                  {plan.summarySlot && (
                    <p className="mt-2 min-h-[40px] text-xs leading-relaxed text-[#52605C]">
                      {plan.summarySlot}
                    </p>
                  )}
                </div>

                <div className="my-5 border-y border-[#DCE4E2] py-5">
                  <TabTransition transitionKey={`${plan.id}-${selectedOption}`}>
                    <p className="text-2xl font-semibold tracking-tight tabular-nums text-[#0F1715]">
                      {displayedPrice}
                    </p>
                  </TabTransition>
                  {plan.priceSubtextSlot && (
                    <p className="mt-1 text-xs text-[#52605C]">{plan.priceSubtextSlot}</p>
                  )}
                </div>

                <button
                  type="button"
                  onClick={() => plan.onCtaClick?.(selectedOption)}
                  className={`mb-6 w-full cursor-pointer rounded-lg border py-2.5 text-xs font-semibold transition-colors ${
                    isFeatured
                      ? 'border-[#00E5A0] bg-[#00E5A0] text-[#0A0F0D] hover:border-[#00CC8E] hover:bg-[#00CC8E]'
                      : 'border-[#0F1715]/15 bg-white text-[#0F1715] hover:border-[#0F1715]/40'
                  }`}
                >
                  {plan.ctaLabel ?? 'Select Slot'}
                </button>

                {plan.featureHeading && (
                  <p className="mb-3 text-xs font-semibold text-[#0F1715]">
                    {plan.featureHeading}
                  </p>
                )}

                <ul className="space-y-2.5">
                  {plan.featureSlots.map((feat, idx) => (
                    <li
                      key={`${plan.id}-feat-${idx}`}
                      className="flex items-start gap-2 text-xs text-[#52605C]"
                    >
                      <Check
                        className="mt-0.5 h-3.5 w-3.5 shrink-0 text-[#00AA78]"
                        strokeWidth={2.5}
                      />
                      <span>{feat}</span>
                    </li>
                  ))}
                </ul>
              </div>
            </article>
          )
        })}
      </div>
    </div>
  )
}
