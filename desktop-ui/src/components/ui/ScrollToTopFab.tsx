import { AnimatePresence, motion, useReducedMotion } from 'framer-motion'
import { ArrowUp } from 'lucide-react'

export interface ScrollToTopFabProps {
  visible: boolean
  onClick: () => void
}

export function ScrollToTopFab({ visible, onClick }: ScrollToTopFabProps) {
  const prefersReduced = useReducedMotion()

  return (
    <AnimatePresence>
      {visible && (
        <motion.button
          type="button"
          onClick={onClick}
          aria-label="Scroll to top"
          title="Scroll to top"
          initial={prefersReduced ? { opacity: 0 } : { opacity: 0, y: 16, scale: 0.9 }}
          animate={prefersReduced ? { opacity: 1 } : { opacity: 1, y: 0, scale: 1 }}
          exit={prefersReduced ? { opacity: 0 } : { opacity: 0, y: 12, scale: 0.9 }}
          whileHover={prefersReduced ? undefined : { scale: 1.06, y: -2 }}
          whileTap={prefersReduced ? undefined : { scale: 0.95 }}
          transition={{ duration: 0.22, ease: [0.22, 1, 0.36, 1] }}
          className="absolute bottom-6 right-7 z-30 flex h-11 w-11 cursor-pointer items-center justify-center rounded-full border border-white/15 bg-[#1E2952] text-white shadow-lg transition-colors hover:bg-[#F0784A]"
        >
          <ArrowUp className="h-4 w-4" strokeWidth={2.25} />
        </motion.button>
      )}
    </AnimatePresence>
  )
}
