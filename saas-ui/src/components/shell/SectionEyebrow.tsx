import type { ReactNode } from 'react'

export interface SectionEyebrowProps {
  index?: string
  icon?: ReactNode
  label: string
  surface?: 'dark' | 'light'
  className?: string
}

export function SectionEyebrow({
  index,
  icon,
  label,
  surface = 'dark',
  className = '',
}: SectionEyebrowProps) {
  const isDark = surface === 'dark'

  return (
    <div className={`inline-flex items-center gap-2.5 ${className}`}>
      {index ? (
        <span
          className={`inline-flex items-center justify-center rounded px-1.5 py-0.5 text-[10px] font-bold tracking-wider ${
            isDark
              ? 'border border-white/12 bg-[#121816] text-[#00E5A0]'
              : 'border border-[#DCE4E2] bg-[#0F1715] text-white'
          }`}
        >
          {index}
        </span>
      ) : icon ? (
        <span className="inline-flex h-5 w-5 items-center justify-center text-[#00E5A0]">
          {icon}
        </span>
      ) : null}

      <span
        className={`text-xs font-medium uppercase tracking-widest ${
          isDark ? 'text-[#94A39E]' : 'text-[#52605C]'
        }`}
      >
        {label}
      </span>
    </div>
  )
}
