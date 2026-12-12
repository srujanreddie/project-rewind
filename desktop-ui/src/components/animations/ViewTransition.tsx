import type { ReactNode } from 'react'
import { AnimatePresence, motion, useReducedMotion } from 'framer-motion'

export interface ViewTransitionProps {
  viewKey: string
  children: ReactNode
  className?: string
}

export function ViewTransition({ viewKey, children, className = '' }: ViewTransitionProps) {
  const prefersReduced = useReducedMotion()

  return (
    <AnimatePresence mode="wait">
      <motion.div
        key={viewKey}
        initial={prefersReduced ? { opacity: 0 } : { opacity: 0, y: 12 }}
        animate={prefersReduced ? { opacity: 1 } : { opacity: 1, y: 0 }}
        exit={prefersReduced ? { opacity: 0 } : { opacity: 0, y: -8 }}
        transition={{ duration: prefersReduced ? 0.1 : 0.26, ease: [0.22, 1, 0.36, 1] }}
        className={className}
      >
        {children}
      </motion.div>
    </AnimatePresence>
  )
}
