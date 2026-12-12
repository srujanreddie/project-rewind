import type { ReactNode } from 'react'
import { AnimatePresence, motion, useReducedMotion } from 'framer-motion'

const CURVE_EASE = [0.22, 1, 0.36, 1] as const

export interface TabTransitionProps {
  transitionKey: string | number
  direction?: 1 | -1
  children: ReactNode
  className?: string
}

export function TabTransition({
  transitionKey,
  direction = 1,
  children,
  className = '',
}: TabTransitionProps) {
  const prefersReduced = useReducedMotion()

  return (
    <AnimatePresence mode="wait" initial={false}>
      <motion.div
        key={transitionKey}
        initial={
          prefersReduced
            ? { opacity: 0 }
            : { opacity: 0, x: 16 * direction }
        }
        animate={prefersReduced ? { opacity: 1 } : { opacity: 1, x: 0 }}
        exit={
          prefersReduced
            ? { opacity: 0 }
            : { opacity: 0, x: -12 * direction }
        }
        transition={{ duration: prefersReduced ? 0.1 : 0.25, ease: CURVE_EASE }}
        className={className}
      >
        {children}
      </motion.div>
    </AnimatePresence>
  )
}
