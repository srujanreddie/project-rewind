import type { ReactNode } from 'react'
import { motion, useReducedMotion } from 'framer-motion'

export type ContrastCardVariant = 'navy' | 'white'

export interface ContrastCardProps {
  variant?: ContrastCardVariant
  eyebrow?: string
  title?: string
  headerActionSlot?: ReactNode
  children: ReactNode
  hoverLift?: boolean
  className?: string
}

export function ContrastCard({
  variant = 'white',
  eyebrow,
  title,
  headerActionSlot,
  children,
  hoverLift = true,
  className = '',
}: ContrastCardProps) {
  const prefersReduced = useReducedMotion()
  const isNavy = variant === 'navy'

  const surfaceClasses = isNavy
    ? 'bg-[#1E2952] text-white border border-white/12'
    : 'bg-white text-[#1A1A1A] border border-[#1E2952]/12'

  return (
    <motion.section
      whileHover={hoverLift && !prefersReduced ? { y: -3 } : undefined}
      transition={{ duration: 0.22, ease: [0.22, 1, 0.36, 1] }}
      className={`rounded-2xl p-6 transition-shadow ${surfaceClasses} ${className}`}
    >
      {(eyebrow || title || headerActionSlot) && (
        <header
          className={`mb-5 flex items-start justify-between gap-4 border-b pb-4 ${
            isNavy ? 'border-white/12' : 'border-[#1E2952]/12'
          }`}
        >
          <div className="min-w-0 space-y-1">
            {eyebrow && (
              <p
                className={`font-editorial text-[10px] ${
                  isNavy ? 'text-[#FFCE8A]' : 'text-[#F0784A]'
                }`}
              >
                {eyebrow}
              </p>
            )}
            {title && (
              <h3
                className={`font-editorial truncate text-sm ${
                  isNavy ? 'text-white' : 'text-[#1E2952]'
                }`}
              >
                {title}
              </h3>
            )}
          </div>
          {headerActionSlot && <div className="shrink-0">{headerActionSlot}</div>}
        </header>
      )}

      <div>{children}</div>
    </motion.section>
  )
}

export interface DataTableSlotProps {
  columns: string[]
  rowCount?: number
  variant?: ContrastCardVariant
  emptySlot?: ReactNode
}

export function DataTableSlot({
  columns,
  rowCount = 0,
  variant = 'white',
  emptySlot,
}: DataTableSlotProps) {
  const isNavy = variant === 'navy'

  return (
    <div className="w-full overflow-x-auto">
      <table className="w-full border-collapse text-left text-sm">
        <thead>
          <tr
            className={`border-b text-[11px] ${
              isNavy
                ? 'border-white/12 text-white/70'
                : 'border-[#1E2952]/12 text-[#555555]'
            }`}
          >
            {columns.map((col, idx) => (
              <th key={`${col}-${idx}`} className="font-editorial px-3 py-3 font-bold">
                {col}
              </th>
            ))}
          </tr>
        </thead>
        <tbody>
          {rowCount <= 0 ? (
            <tr>
              <td colSpan={Math.max(1, columns.length)} className="px-3 py-10 text-center">
                {emptySlot ?? (
                  <div
                    className={`mx-auto max-w-sm rounded-xl border border-dashed px-4 py-5 text-xs ${
                      isNavy
                        ? 'border-white/15 bg-white/5 text-white/65'
                        : 'border-[#1E2952]/20 bg-[#FFF5EC] text-[#555555]'
                    }`}
                  >
                    Structural table slot ready for row bindings.
                  </div>
                )}
              </td>
            </tr>
          ) : (
            Array.from({ length: rowCount }).map((_, rowIdx) => (
              <tr
                key={rowIdx}
                className={`border-b last:border-b-0 ${
                  isNavy ? 'border-white/10' : 'border-[#1E2952]/10'
                }`}
              >
                {columns.map((_, colIdx) => (
                  <td key={colIdx} className="px-3 py-3.5">
                    <span
                      className={`inline-block h-3 w-full max-w-[140px] rounded-full ${
                        isNavy ? 'bg-white/12' : 'bg-[#1E2952]/10'
                      }`}
                    />
                  </td>
                ))}
              </tr>
            ))
          )}
        </tbody>
      </table>
    </div>
  )
}

export interface SplitViewSlotProps {
  leftSlot: ReactNode
  rightSlot: ReactNode
  ratio?: '50-50' | '60-40' | '40-60'
  className?: string
}

export function SplitViewSlot({
  leftSlot,
  rightSlot,
  ratio = '60-40',
  className = '',
}: SplitViewSlotProps) {
  const colsClass =
    ratio === '60-40'
      ? 'lg:grid-cols-[3fr_2fr]'
      : ratio === '40-60'
        ? 'lg:grid-cols-[2fr_3fr]'
        : 'lg:grid-cols-2'

  return (
    <div className={`grid grid-cols-1 gap-5 ${colsClass} ${className}`}>
      <div className="min-w-0">{leftSlot}</div>
      <div className="min-w-0">{rightSlot}</div>
    </div>
  )
}
