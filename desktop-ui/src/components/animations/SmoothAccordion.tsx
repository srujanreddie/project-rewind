import type { ReactNode } from 'react'
import { AnimatePresence, motion, useReducedMotion } from 'framer-motion'

export interface SmoothAccordionProps {
  id: string
  isOpen: boolean
  onToggle: () => void
  header: ReactNode
  children: ReactNode
  className?: string
  buttonClassName?: string
}

export function SmoothAccordion({
  id,
  isOpen,
  onToggle,
  header,
  children,
  className = '',
  buttonClassName = '',
}: SmoothAccordionProps) {
  const prefersReduced = useReducedMotion()
  const panelId = `${id}-panel`
  const headerId = `${id}-header`

  return (
    <div className={className}>
      <button
        id={headerId}
        type="button"
        aria-expanded={isOpen}
        aria-controls={panelId}
        onClick={onToggle}
        className={`flex w-full items-center justify-between gap-4 text-left transition-colors ${buttonClassName}`}
      >
        <div className="min-w-0 flex-1">{header}</div>

        {/* Crisp rotating + / - indicator */}
        <span
          aria-hidden="true"
          className="relative flex h-7 w-7 shrink-0 items-center justify-center rounded-full border border-white/15"
        >
          <span className="h-[1.5px] w-3 bg-current" />
          <motion.span
            initial={false}
            animate={{ rotate: isOpen ? 90 : 0, opacity: isOpen ? 0 : 1 }}
            transition={{ duration: prefersReduced ? 0.05 : 0.24, ease: [0.22, 1, 0.36, 1] }}
            className="absolute h-3 w-[1.5px] bg-current"
          />
        </span>
      </button>

      <AnimatePresence initial={false}>
        {isOpen && (
          <motion.div
            id={panelId}
            role="region"
            aria-labelledby={headerId}
            initial={prefersReduced ? { opacity: 0 } : { height: 0, opacity: 0 }}
            animate={prefersReduced ? { opacity: 1 } : { height: 'auto', opacity: 1 }}
            exit={prefersReduced ? { opacity: 0 } : { height: 0, opacity: 0 }}
            transition={{ duration: prefersReduced ? 0.1 : 0.32, ease: [0.22, 1, 0.36, 1] }}
            className="overflow-hidden"
          >
            {children}
          </motion.div>
        )}
      </AnimatePresence>
    </div>
  )
}
