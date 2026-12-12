import { useEffect, useState } from 'react'
import { animate, useMotionValue, useReducedMotion } from 'framer-motion'

export interface CountUpProps {
  value: number | null | undefined
  from?: number
  duration?: number
  decimals?: number
  prefix?: string
  suffix?: string
  placeholder?: string
  className?: string
}

export function CountUp({
  value,
  from = 0,
  duration = 0.9,
  decimals = 0,
  prefix = '',
  suffix = '',
  placeholder = '--',
  className = '',
}: CountUpProps) {
  const prefersReduced = useReducedMotion()
  const motionValue = useMotionValue(from)
  const [display, setDisplay] = useState<string>(() =>
    value === null || value === undefined ? placeholder : from.toFixed(decimals),
  )

  useEffect(() => {
    if (value === null || value === undefined) {
      setDisplay(placeholder)
      return
    }

    if (prefersReduced) {
      setDisplay(value.toLocaleString(undefined, {
        minimumFractionDigits: decimals,
        maximumFractionDigits: decimals,
      }))
      return
    }

    motionValue.set(from)
    const controls = animate(motionValue, value, {
      duration,
      ease: [0.22, 1, 0.36, 1],
      onUpdate: (latest) => {
        setDisplay(
          latest.toLocaleString(undefined, {
            minimumFractionDigits: decimals,
            maximumFractionDigits: decimals,
          }),
        )
      },
    })

    return () => controls.stop()
  }, [value, from, duration, decimals, placeholder, prefersReduced, motionValue])

  if (value === null || value === undefined) {
    return <span className={`tabular-nums ${className}`}>{placeholder}</span>
  }

  return (
    <span className={`tabular-nums ${className}`}>
      {prefix}
      {display}
      {suffix}
    </span>
  )
}
