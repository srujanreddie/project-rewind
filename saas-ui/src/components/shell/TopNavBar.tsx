import { useState, type ReactNode } from 'react'
import { AnimatePresence, motion, useReducedMotion } from 'framer-motion'
import { ArrowRightToLine, ChevronDown, Mail, Maximize2, Minimize2, Search } from 'lucide-react'

export interface TopNavLink {
  id: string
  label: string
  hasDropdown?: boolean
  dropdownItems?: { id: string; label: string }[]
}

export interface TopNavBarProps {
  brandSlot?: ReactNode
  links: TopNavLink[]
  activeLinkId?: string
  onSelectLink?: (id: string) => void
  onSearchClick?: () => void
  onMailClick?: () => void
  onActionIconClick?: () => void
  isFullScreen?: boolean
  onToggleFullScreen?: () => void
  ctaLabel?: string
  onCtaClick?: () => void
  surface?: 'dark' | 'light'
}

export function TopNavBar({
  brandSlot,
  links,
  activeLinkId,
  onSelectLink,
  onSearchClick,
  onMailClick,
  onActionIconClick,
  isFullScreen = false,
  onToggleFullScreen,
  ctaLabel = 'Primary CTA',
  onCtaClick,
  surface = 'dark',
}: TopNavBarProps) {
  const prefersReduced = useReducedMotion()
  const [openDropdownId, setOpenDropdownId] = useState<string | null>(null)
  const isDark = surface === 'dark'

  const iconBtnClass = `inline-flex h-9 w-9 cursor-pointer items-center justify-center rounded-lg border transition-colors ${
    isDark
      ? 'border-white/10 bg-[#121816] text-[#94A39E] hover:border-[#00E5A0]/50 hover:text-white'
      : 'border-black/10 bg-white text-[#52605C] hover:border-[#0F1715]/30 hover:text-[#0F1715]'
  }`

  return (
    <header
      className={`sticky top-0 z-40 border-b backdrop-blur-md ${
        isDark
          ? 'border-white/8 bg-[#0A0F0D]/85 text-white'
          : 'border-[#DCE4E2] bg-[#F8FAFA]/90 text-[#0F1715]'
      }`}
    >
      <div className="mx-auto flex h-16 max-w-7xl items-center justify-between gap-4 px-5 lg:px-8">
        {/* Left: Brand Wordmark Slot */}
        <div className="flex shrink-0 items-center">
          {brandSlot ?? (
            <span className="text-base font-bold tracking-tight">
              Brand<span className="text-[#00E5A0]">Slot</span>
            </span>
          )}
        </div>

        {/* Center: Bordered Pill / Rounded Nav Container */}
        <nav
          aria-label="Top navigation"
          className={`relative hidden items-center gap-1 rounded-lg border px-1.5 py-1 md:flex ${
            isDark
              ? 'border-white/10 bg-[#121816]/80'
              : 'border-black/10 bg-[#EDF2F1]/70'
          }`}
        >
          {links.map((link) => {
            const isActive = link.id === activeLinkId
            const isOpen = openDropdownId === link.id

            return (
              <div
                key={link.id}
                className="relative"
                onMouseLeave={() => {
                  if (isOpen) setOpenDropdownId(null)
                }}
              >
                <button
                  type="button"
                  onClick={() => {
                    onSelectLink?.(link.id)
                    if (link.hasDropdown) {
                      setOpenDropdownId((prev) => (prev === link.id ? null : link.id))
                    }
                  }}
                  aria-expanded={link.hasDropdown ? isOpen : undefined}
                  className={`inline-flex cursor-pointer items-center gap-1.5 rounded-md px-3 py-1.5 text-xs font-medium transition-colors ${
                    isActive
                      ? isDark
                        ? 'bg-white/10 text-[#00E5A0]'
                        : 'bg-white text-[#0F1715]'
                      : isDark
                        ? 'text-[#94A39E] hover:text-white'
                        : 'text-[#52605C] hover:text-[#0F1715]'
                  }`}
                >
                  <span>{link.label}</span>
                  {link.hasDropdown && (
                    <ChevronDown
                      className={`h-3.5 w-3.5 transition-transform duration-200 ${
                        isOpen ? 'rotate-180' : ''
                      }`}
                    />
                  )}
                </button>

                <AnimatePresence>
                  {link.hasDropdown && isOpen && link.dropdownItems && (
                    <motion.div
                      initial={prefersReduced ? { opacity: 0 } : { opacity: 0, y: 6 }}
                      animate={prefersReduced ? { opacity: 1 } : { opacity: 1, y: 0 }}
                      exit={prefersReduced ? { opacity: 0 } : { opacity: 0, y: 4 }}
                      transition={{ duration: 0.16 }}
                      className={`absolute left-0 top-full mt-2 w-48 rounded-xl border p-1.5 ${
                        isDark
                          ? 'border-white/10 bg-[#121816] text-white'
                          : 'border-[#DCE4E2] bg-white text-[#0F1715]'
                      }`}
                    >
                      {link.dropdownItems.map((sub) => (
                        <button
                          key={sub.id}
                          type="button"
                          onClick={() => {
                            onSelectLink?.(sub.id)
                            setOpenDropdownId(null)
                          }}
                          className={`block w-full cursor-pointer rounded-lg px-3 py-2 text-left text-xs transition-colors ${
                            isDark
                              ? 'text-[#94A39E] hover:bg-white/6 hover:text-[#00E5A0]'
                              : 'text-[#52605C] hover:bg-[#EDF2F1] hover:text-[#0F1715]'
                          }`}
                        >
                          {sub.label}
                        </button>
                      ))}
                    </motion.div>
                  )}
                </AnimatePresence>
              </div>
            )
          })}
        </nav>

        {/* Right: Square Utility Buttons + Electric Mint CTA */}
        <div className="flex shrink-0 items-center gap-2">
          <button
            type="button"
            onClick={onSearchClick}
            aria-label="Search utility"
            className={iconBtnClass}
          >
            <Search className="h-4 w-4" strokeWidth={1.75} />
          </button>
          <button
            type="button"
            onClick={onMailClick}
            aria-label="Contact utility"
            className={iconBtnClass}
          >
            <Mail className="h-4 w-4" strokeWidth={1.75} />
          </button>
          <button
            type="button"
            onClick={onActionIconClick}
            aria-label="Action utility"
            className={iconBtnClass}
          >
            <ArrowRightToLine className="h-4 w-4" strokeWidth={1.75} />
          </button>

          {onToggleFullScreen && (
            <button
              type="button"
              onClick={onToggleFullScreen}
              aria-label={isFullScreen ? 'Exit full screen (F11)' : 'Enter full screen (F11)'}
              aria-pressed={isFullScreen}
              title={isFullScreen ? 'Exit Full Screen (F11 / Esc)' : 'Full Screen (F11)'}
              className={`${iconBtnClass} ${
                isFullScreen
                  ? isDark
                    ? 'border-[#00E5A0]/50 bg-[#00E5A0]/12 text-[#00E5A0]'
                    : 'border-[#00CC8E] bg-[#EDF2F1] text-[#0F1715]'
                  : ''
              }`}
            >
              {isFullScreen ? (
                <Minimize2 className="h-4 w-4" strokeWidth={1.75} />
              ) : (
                <Maximize2 className="h-4 w-4" strokeWidth={1.75} />
              )}
            </button>
          )}

          <button
            type="button"
            onClick={onCtaClick}
            className="ml-1 inline-flex h-9 cursor-pointer items-center rounded-lg bg-[#00E5A0] px-4 text-xs font-semibold text-[#0A0F0D] transition-colors hover:bg-[#00CC8E]"
          >
            {ctaLabel}
          </button>
        </div>
      </div>
    </header>
  )
}
