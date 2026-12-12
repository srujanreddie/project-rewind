import { useState, type ReactNode } from 'react'
import { SmoothAccordion } from '../animations/SmoothAccordion'

export interface AccordionSlotItem {
  id: string
  title: string
  meta?: string
  contentSlot: ReactNode
}

export interface InteractiveAccordionPanelProps {
  eyebrow?: string
  heading?: string
  items: AccordionSlotItem[]
  allowMultiple?: boolean
  defaultOpenId?: string | null
  className?: string
}

export function InteractiveAccordionPanel({
  eyebrow,
  heading,
  items,
  allowMultiple = false,
  defaultOpenId = null,
  className = '',
}: InteractiveAccordionPanelProps) {
  const [openIds, setOpenIds] = useState<string[]>(() =>
    defaultOpenId ? [defaultOpenId] : [],
  )

  const toggleItem = (id: string) => {
    setOpenIds((prev) => {
      const isCurrentlyOpen = prev.includes(id)
      if (isCurrentlyOpen) {
        return prev.filter((x) => x !== id)
      }
      return allowMultiple ? [...prev, id] : [id]
    })
  }

  return (
    <section
      className={`rounded-2xl border border-white/12 bg-[#1E2952] p-6 text-white ${className}`}
    >
      {(eyebrow || heading) && (
        <header className="mb-4 border-b border-white/12 pb-4">
          {eyebrow && (
            <p className="font-editorial text-[10px] text-[#FFCE8A]">{eyebrow}</p>
          )}
          {heading && (
            <h3 className="font-editorial mt-1 text-sm text-white">{heading}</h3>
          )}
        </header>
      )}

      <div className="divide-y divide-white/12">
        {items.map((item) => {
          const isOpen = openIds.includes(item.id)
          return (
            <SmoothAccordion
              key={item.id}
              id={item.id}
              isOpen={isOpen}
              onToggle={() => toggleItem(item.id)}
              buttonClassName="py-4 hover:text-[#FFCE8A]"
              header={
                <div className="flex items-center justify-between gap-3">
                  <span className="font-editorial text-xs text-current">{item.title}</span>
                  {item.meta && (
                    <span className="rounded-full border border-white/15 px-2.5 py-0.5 text-[11px] font-medium text-white/70">
                      {item.meta}
                    </span>
                  )}
                </div>
              }
            >
              <div className="pb-4 pt-1 text-sm leading-relaxed text-white/80">
                {item.contentSlot}
              </div>
            </SmoothAccordion>
          )
        })}
      </div>
    </section>
  )
}
