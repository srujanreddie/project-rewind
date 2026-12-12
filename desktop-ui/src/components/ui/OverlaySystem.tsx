import { useEffect, useRef, type ReactNode } from 'react'
import { AnimatePresence, motion, useReducedMotion } from 'framer-motion'
import { X } from 'lucide-react'

export interface OverlayProps {
  isOpen: boolean
  onClose: () => void
  title: string
  eyebrow?: string
  children: ReactNode
  footerSlot?: ReactNode
}

function useEscapeAndInitialFocus(isOpen: boolean, onClose: () => void) {
  const closeButtonRef = useRef<HTMLButtonElement>(null)

  useEffect(() => {
    if (!isOpen) return

    const previousFocus = document.activeElement as HTMLElement | null
    closeButtonRef.current?.focus()

    const onKeyDown = (e: KeyboardEvent) => {
      if (e.key === 'Escape') {
        e.stopPropagation()
        onClose()
      }
    }

    window.addEventListener('keydown', onKeyDown)
    return () => {
      window.removeEventListener('keydown', onKeyDown)
      previousFocus?.focus?.()
    }
  }, [isOpen, onClose])

  return closeButtonRef
}

export function SlideOverDrawer({
  isOpen,
  onClose,
  title,
  eyebrow,
  children,
  footerSlot,
}: OverlayProps) {
  const prefersReduced = useReducedMotion()
  const closeBtnRef = useEscapeAndInitialFocus(isOpen, onClose)

  return (
    <AnimatePresence>
      {isOpen && (
        <div className="fixed inset-0 top-10 z-50 flex justify-end">
          <motion.div
            aria-hidden="true"
            initial={{ opacity: 0 }}
            animate={{ opacity: 1 }}
            exit={{ opacity: 0 }}
            transition={{ duration: prefersReduced ? 0.1 : 0.22 }}
            onClick={onClose}
            className="absolute inset-0 bg-[#1E2952]/35 backdrop-blur-sm"
          />

          <motion.aside
            role="dialog"
            aria-modal="true"
            aria-label={title}
            initial={prefersReduced ? { opacity: 0 } : { x: '100%' }}
            animate={prefersReduced ? { opacity: 1 } : { x: 0 }}
            exit={prefersReduced ? { opacity: 0 } : { x: '100%' }}
            transition={{ duration: prefersReduced ? 0.12 : 0.3, ease: [0.22, 1, 0.36, 1] }}
            className="relative z-10 flex h-full w-full max-w-md flex-col border-l border-[#1E2952]/12 bg-[#FFF5EC] text-[#1A1A1A] shadow-2xl"
          >
            <header className="flex items-start justify-between gap-4 border-b border-[#1E2952]/12 bg-white px-6 py-5">
              <div className="min-w-0">
                {eyebrow && (
                  <p className="font-editorial text-[10px] text-[#F0784A]">{eyebrow}</p>
                )}
                <h2 className="font-editorial mt-1 truncate text-sm text-[#1E2952]">
                  {title}
                </h2>
              </div>
              <button
                ref={closeBtnRef}
                type="button"
                onClick={onClose}
                aria-label="Close drawer"
                className="flex h-8 w-8 shrink-0 cursor-pointer items-center justify-center rounded-full border border-[#1E2952]/15 text-[#1E2952] transition-colors hover:bg-[#1E2952] hover:text-white"
              >
                <X className="h-4 w-4" />
              </button>
            </header>

            <div className="editorial-scroll flex-1 overflow-y-auto p-6">{children}</div>

            {footerSlot && (
              <footer className="border-t border-[#1E2952]/12 bg-white px-6 py-4">
                {footerSlot}
              </footer>
            )}
          </motion.aside>
        </div>
      )}
    </AnimatePresence>
  )
}

export function ModalDialog({
  isOpen,
  onClose,
  title,
  eyebrow,
  children,
  footerSlot,
}: OverlayProps) {
  const prefersReduced = useReducedMotion()
  const closeBtnRef = useEscapeAndInitialFocus(isOpen, onClose)

  return (
    <AnimatePresence>
      {isOpen && (
        <div className="fixed inset-0 top-10 z-50 flex items-center justify-center p-6">
          <motion.div
            aria-hidden="true"
            initial={{ opacity: 0 }}
            animate={{ opacity: 1 }}
            exit={{ opacity: 0 }}
            transition={{ duration: prefersReduced ? 0.1 : 0.2 }}
            onClick={onClose}
            className="absolute inset-0 bg-[#1E2952]/40 backdrop-blur-sm"
          />

          <motion.section
            role="dialog"
            aria-modal="true"
            aria-label={title}
            initial={prefersReduced ? { opacity: 0 } : { opacity: 0, scale: 0.96, y: 12 }}
            animate={prefersReduced ? { opacity: 1 } : { opacity: 1, scale: 1, y: 0 }}
            exit={prefersReduced ? { opacity: 0 } : { opacity: 0, scale: 0.96, y: 8 }}
            transition={{ duration: prefersReduced ? 0.12 : 0.25, ease: [0.22, 1, 0.36, 1] }}
            className="relative z-10 flex max-h-[85vh] w-full max-w-xl flex-col overflow-hidden rounded-2xl border border-[#1E2952]/15 bg-[#FFF5EC] text-[#1A1A1A] shadow-2xl"
          >
            <header className="flex items-start justify-between gap-4 border-b border-[#1E2952]/12 bg-[#FFCE8A] px-6 py-5">
              <div className="min-w-0">
                {eyebrow && (
                  <p className="font-editorial text-[10px] text-[#1E2952]">{eyebrow}</p>
                )}
                <h2 className="font-editorial mt-1 truncate text-sm text-[#1E2952]">
                  {title}
                </h2>
              </div>
              <button
                ref={closeBtnRef}
                type="button"
                onClick={onClose}
                aria-label="Close modal"
                className="flex h-8 w-8 shrink-0 cursor-pointer items-center justify-center rounded-full border border-[#1E2952]/20 bg-white/70 text-[#1E2952] transition-colors hover:bg-[#1E2952] hover:text-white"
              >
                <X className="h-4 w-4" />
              </button>
            </header>

            <div className="editorial-scroll flex-1 overflow-y-auto p-6">{children}</div>

            {footerSlot && (
              <footer className="border-t border-[#1E2952]/12 bg-white px-6 py-4">
                {footerSlot}
              </footer>
            )}
          </motion.section>
        </div>
      )}
    </AnimatePresence>
  )
}
