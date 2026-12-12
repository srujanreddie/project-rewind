import type { ReactNode } from 'react'
import { motion, useReducedMotion, type HTMLMotionProps } from 'framer-motion'
import { ChevronsRight } from 'lucide-react'

export interface PrimaryPillButtonProps
  extends Omit<HTMLMotionProps<'button'>, 'children'> {
  children: ReactNode
  variant?: 'coral' | 'navy' | 'outline'
  showArrows?: boolean
  size?: 'md' | 'lg'
}

export function PrimaryPillButton({
  children,
  variant = 'coral',
  showArrows = true,
  size = 'md',
  className = '',
  type = 'button',
  ...rest
}: PrimaryPillButtonProps) {
  const prefersReduced = useReducedMotion()

  const variantClasses =
    variant === 'coral'
      ? 'bg-[#F0784A] text-white hover:bg-[#DC6336] border border-transparent'
      : variant === 'navy'
        ? 'bg-[#1E2952] text-white hover:bg-[#27366B] border border-white/12'
        : 'bg-white text-[#1E2952] hover:bg-[#F5E6D8] border border-[#1E2952]/18'

  const sizeClasses = size === 'lg' ? 'px-7 py-3.5 text-xs' : 'px-5 py-2.5 text-[11px]'

  return (
    <motion.button
      type={type}
      whileHover={prefersReduced ? undefined : { scale: 1.02 }}
      whileTap={prefersReduced ? undefined : { scale: 0.98 }}
      transition={{ duration: 0.18, ease: [0.22, 1, 0.36, 1] }}
      className={`group inline-flex cursor-pointer items-center gap-2 rounded-full font-editorial transition-colors disabled:cursor-not-allowed disabled:opacity-50 ${variantClasses} ${sizeClasses} ${className}`}
      {...rest}
    >
      <span>{children}</span>
      {showArrows && (
        <ChevronsRight
          aria-hidden="true"
          className="h-4 w-4 shrink-0 transition-transform duration-200 ease-out group-hover:translate-x-1"
          strokeWidth={2.25}
        />
      )}
    </motion.button>
  )
}
