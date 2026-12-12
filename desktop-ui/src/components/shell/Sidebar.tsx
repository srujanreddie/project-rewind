import type { ReactNode } from 'react'
import { motion, useReducedMotion } from 'framer-motion'
import type { LucideIcon } from 'lucide-react'
import { PrimaryPillButton } from '../ui/PrimaryPillButton'

export interface SidebarNavItem {
  id: string
  label: string
  icon: LucideIcon
  badge?: string
}

export interface SidebarProps {
  items: SidebarNavItem[]
  activeId: string
  onSelect: (id: string) => void
  brandSlot?: ReactNode
  ctaLabel?: string
  onCtaClick?: () => void
  footerNote?: string
}

export function Sidebar({
  items,
  activeId,
  onSelect,
  brandSlot,
  ctaLabel = 'Primary Action',
  onCtaClick,
  footerNote,
}: SidebarProps) {
  const prefersReduced = useReducedMotion()

  return (
    <aside
      aria-label="Primary navigation"
      className="flex h-full w-64 shrink-0 flex-col border-r border-white/12 bg-[#1E2952] text-white"
    >
      {/* Top: Brand Mark / Logo Slot */}
      <div className="border-b border-white/12 px-5 py-6">
        {brandSlot ?? (
          <div className="flex items-center gap-3">
            <div className="flex h-10 w-10 shrink-0 items-center justify-center rounded-xl border border-white/12 bg-white/10">
              <span className="font-editorial text-xs text-[#FFCE8A]">UI</span>
            </div>
            <div className="min-w-0">
              <p className="font-editorial truncate text-xs text-white">Brand Slot</p>
              <p className="truncate text-[11px] text-white/60">System Shell</p>
            </div>
          </div>
        )}
      </div>

      {/* Middle: Stacked Uppercase Navigation Items */}
      <nav className="editorial-scroll flex-1 space-y-1.5 overflow-y-auto px-3 py-5">
        {items.map((item) => {
          const Icon = item.icon
          const isActive = item.id === activeId

          return (
            <button
              key={item.id}
              type="button"
              onClick={() => onSelect(item.id)}
              aria-current={isActive ? 'page' : undefined}
              className={`group relative flex w-full items-center gap-3 rounded-full px-4 py-3 text-left transition-colors ${
                isActive ? 'text-white' : 'text-white/75 hover:bg-white/6 hover:text-white'
              }`}
            >
              {isActive && (
                <motion.span
                  layoutId="sidebar-active-pill"
                  transition={{
                    duration: prefersReduced ? 0.05 : 0.28,
                    ease: [0.22, 1, 0.36, 1],
                  }}
                  className="absolute inset-0 rounded-full bg-[#F0784A]"
                />
              )}

              <Icon
                className="relative z-10 h-4 w-4 shrink-0 transition-transform duration-200 group-hover:scale-105"
                strokeWidth={2}
              />
              <span className="font-editorial relative z-10 flex-1 truncate text-[11px]">
                {item.label}
              </span>

              {item.badge && (
                <span
                  className={`relative z-10 rounded-full px-2 py-0.5 text-[10px] font-semibold ${
                    isActive
                      ? 'bg-white/20 text-white'
                      : 'border border-white/15 bg-white/8 text-white/80'
                  }`}
                >
                  {item.badge}
                </span>
              )}
            </button>
          )
        })}
      </nav>

      {/* Bottom: Pinned Primary Coral-Orange Pill CTA */}
      <div className="border-t border-white/12 p-4">
        <PrimaryPillButton
          onClick={onCtaClick}
          className="w-full justify-center"
        >
          {ctaLabel}
        </PrimaryPillButton>
        {footerNote && (
          <p className="mt-3 text-center text-[11px] text-white/50">{footerNote}</p>
        )}
      </div>
    </aside>
  )
}
