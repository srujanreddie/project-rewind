import type { ReactNode } from 'react'
import { motion, useReducedMotion, type Variants } from 'framer-motion'

const EDITORIAL_EASE = [0.22, 1, 0.36, 1] as const

export interface FadeInStaggerProps {
  children: ReactNode
  className?: string
  staggerDelay?: number
  delayChildren?: number
}

export function FadeInStagger({
  children,
  className = '',
  staggerDelay = 0.08,
  delayChildren = 0.04,
}: FadeInStaggerProps) {
  const prefersReduced = useReducedMotion()

  const containerVariants: Variants = {
    hidden: { opacity: 0 },
    visible: {
      opacity: 1,
      transition: prefersReduced
        ? { duration: 0.12 }
        : {
            staggerChildren: staggerDelay,
            delayChildren,
          },
    },
  }

  return (
    <motion.div
      variants={containerVariants}
      initial="hidden"
      animate="visible"
      className={className}
    >
      {children}
    </motion.div>
  )
}

export interface FadeInStaggerItemProps {
  children: ReactNode
  className?: string
}

export function FadeInStaggerItem({ children, className = '' }: FadeInStaggerItemProps) {
  const prefersReduced = useReducedMotion()

  const itemVariants: Variants = {
    hidden: prefersReduced ? { opacity: 0 } : { opacity: 0, y: 20 },
    visible: {
      opacity: 1,
      y: 0,
      transition: {
        duration: prefersReduced ? 0.12 : 0.45,
        ease: EDITORIAL_EASE,
      },
    },
  }

  return (
    <motion.div variants={itemVariants} className={className}>
      {children}
    </motion.div>
  )
}
