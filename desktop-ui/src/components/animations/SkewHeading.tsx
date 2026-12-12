import type { ReactNode } from 'react'
import { motion, useReducedMotion } from 'framer-motion'

export interface SkewHeadingProps {
  children: ReactNode
  as?: 'h1' | 'h2' | 'h3' | 'h4'
  className?: string
  delay?: number
}

const EDITORIAL_EASE = [0.22, 1, 0.36, 1] as const

export function SkewHeading({
  children,
  as = 'h2',
  className = '',
  delay = 0,
}: SkewHeadingProps) {
  const prefersReduced = useReducedMotion()
  const MotionTag = motion[as]

  return (
    <MotionTag
      initial={prefersReduced ? { opacity: 0 } : { opacity: 0, x: -32, skewX: -10 }}
      animate={prefersReduced ? { opacity: 1 } : { opacity: 1, x: 0, skewX: 0 }}
      transition={{ duration: prefersReduced ? 0.15 : 0.55, delay, ease: EDITORIAL_EASE }}
      className={`font-editorial ${className}`}
    >
      {children}
    </MotionTag>
  )
}
