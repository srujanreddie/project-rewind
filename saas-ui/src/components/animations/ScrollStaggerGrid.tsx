import type { ReactNode } from 'react'
import { motion, useReducedMotion, type Variants } from 'framer-motion'

const CURVE_EASE = [0.22, 1, 0.36, 1] as const

export interface ScrollStaggerGridProps {
  children: ReactNode
  className?: string
  staggerChildren?: number
}

export function ScrollStaggerGrid({
  children,
  className = '',
  staggerChildren = 0.08,
}: ScrollStaggerGridProps) {
  const prefersReduced = useReducedMotion()

  const variants: Variants = {
    hidden: { opacity: 0 },
    visible: {
      opacity: 1,
      transition: prefersReduced
        ? { duration: 0.12 }
        : {
            staggerChildren,
            delayChildren: 0.04,
          },
    },
  }

  return (
    <motion.div
      variants={variants}
      initial="hidden"
      whileInView="visible"
      viewport={{ once: true, amount: 0.2 }}
      className={className}
    >
      {children}
    </motion.div>
  )
}

export interface ScrollStaggerItemProps {
  children: ReactNode
  className?: string
}

export function ScrollStaggerItem({
  children,
  className = '',
}: ScrollStaggerItemProps) {
  const prefersReduced = useReducedMotion()

  const itemVariants: Variants = {
    hidden: prefersReduced ? { opacity: 0 } : { opacity: 0, y: 20 },
    visible: {
      opacity: 1,
      y: 0,
      transition: {
        duration: prefersReduced ? 0.12 : 0.44,
        ease: CURVE_EASE,
      },
    },
  }

  return (
    <motion.div variants={itemVariants} className={className}>
      {children}
    </motion.div>
  )
}
