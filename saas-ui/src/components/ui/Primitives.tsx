import type { ReactNode } from 'react'
import { ArrowRight, Image as ImageIcon } from 'lucide-react'

export type BadgeTone = 'neutral' | 'emerald' | 'sky' | 'amber' | 'violet'

export interface CategoryBadgePillProps {
  label: string
  icon?: ReactNode
  tone?: BadgeTone
  surface?: 'dark' | 'light'
  className?: string
}

const TONE_MAP_DARK: Record<BadgeTone, string> = {
  neutral: 'border-white/12 bg-white/6 text-[#94A39E]',
  emerald: 'border-[#00E5A0]/30 bg-[#00E5A0]/12 text-[#00E5A0]',
  sky: 'border-sky-400/30 bg-sky-400/12 text-sky-300',
  amber: 'border-amber-400/30 bg-amber-400/12 text-amber-300',
  violet: 'border-violet-400/30 bg-violet-400/12 text-violet-300',
}

const TONE_MAP_LIGHT: Record<BadgeTone, string> = {
  neutral: 'border-[#DCE4E2] bg-white text-[#52605C]',
  emerald: 'border-[#00CC8E]/40 bg-[#00E5A0]/15 text-[#0F1715]',
  sky: 'border-sky-600/25 bg-sky-500/10 text-sky-800',
  amber: 'border-amber-600/25 bg-amber-500/10 text-amber-800',
  violet: 'border-violet-600/25 bg-violet-500/10 text-violet-800',
}

export function CategoryBadgePill({
  label,
  icon,
  tone = 'neutral',
  surface = 'dark',
  className = '',
}: CategoryBadgePillProps) {
  const styles = surface === 'dark' ? TONE_MAP_DARK[tone] : TONE_MAP_LIGHT[tone]

  return (
    <span
      className={`inline-flex items-center gap-1 rounded-md border px-2 py-0.5 text-[10px] font-semibold uppercase tracking-wider ${styles} ${className}`}
    >
      {icon && <span className="shrink-0">{icon}</span>}
      <span>{label}</span>
    </span>
  )
}

export interface MintActionLinkProps {
  label?: string
  onClick?: () => void
  surface?: 'dark' | 'light'
  className?: string
}

export function MintActionLink({
  label = 'Action',
  onClick,
  surface = 'dark',
  className = '',
}: MintActionLinkProps) {
  return (
    <button
      type="button"
      onClick={onClick}
      className={`group inline-flex cursor-pointer items-center gap-1.5 text-xs font-medium transition-colors ${
        surface === 'dark'
          ? 'text-[#00E5A0] hover:text-white'
          : 'text-[#00AA78] hover:text-[#0F1715]'
      } ${className}`}
    >
      <span>{label}</span>
      <ArrowRight
        className="h-3.5 w-3.5 transition-transform duration-200 group-hover:translate-x-1"
        strokeWidth={2}
      />
    </button>
  )
}

export interface MediaSlotProps {
  media?: ReactNode
  label?: string
  surface?: 'dark' | 'light'
  aspectClassName?: string
  className?: string
}

export function MediaSlot({
  media,
  label = 'Media Slot',
  surface = 'dark',
  aspectClassName = 'aspect-16/10',
  className = '',
}: MediaSlotProps) {
  const isDark = surface === 'dark'

  return (
    <div
      className={`flex items-center justify-center overflow-hidden rounded-lg border border-dashed ${aspectClassName} ${
        isDark
          ? 'border-white/12 bg-[#0A0F0D] text-[#94A39E]'
          : 'border-[#DCE4E2] bg-[#EDF2F1] text-[#52605C]'
      } ${className}`}
    >
      {media ?? (
        <div className="flex flex-col items-center gap-1.5 px-3 text-center">
          <ImageIcon className="h-5 w-5 opacity-55" strokeWidth={1.5} />
          <span className="text-[10px] font-medium uppercase tracking-widest opacity-70">
            {label}
          </span>
        </div>
      )}
    </div>
  )
}
