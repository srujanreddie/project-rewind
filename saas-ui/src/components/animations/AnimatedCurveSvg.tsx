import { motion, useReducedMotion } from 'framer-motion'

export interface CurveMilestoneNode {
  id: string
  x: number
  y: number
  label: string
  meta?: string
}

export interface AnimatedCurveSvgProps {
  nodes?: CurveMilestoneNode[]
  xAxisLabels?: string[]
  yAxisLabels?: string[]
  className?: string
}

const DEFAULT_MILESTONES: CurveMilestoneNode[] = [
  { id: 'm1', x: 70, y: 158, label: 'Node 01', meta: '00' },
  { id: 'm2', x: 240, y: 132, label: 'Node 02', meta: '01' },
  { id: 'm3', x: 430, y: 92, label: 'Node 03', meta: '02' },
  { id: 'm4', x: 640, y: 46, label: 'Node 04', meta: '03' },
]

function buildSmoothCurvePath(points: CurveMilestoneNode[]): string {
  if (points.length === 0) return ''
  if (points.length === 1) return `M ${points[0].x} ${points[0].y}`

  let d = `M ${points[0].x} ${points[0].y}`
  for (let i = 0; i < points.length - 1; i++) {
    const curr = points[i]
    const next = points[i + 1]
    const midX = (curr.x + next.x) / 2
    d += ` C ${midX} ${curr.y}, ${midX} ${next.y}, ${next.x} ${next.y}`
  }
  return d
}

export function AnimatedCurveSvg({
  nodes = DEFAULT_MILESTONES,
  xAxisLabels = ['Slot A', 'Slot B', 'Slot C', 'Slot D'],
  yAxisLabels = ['100', '50', '0'],
  className = '',
}: AnimatedCurveSvgProps) {
  const prefersReduced = useReducedMotion()
  const pathData = buildSmoothCurvePath(nodes)

  return (
    <div className={`w-full ${className}`}>
      <div className="flex gap-3">
        {/* Y-Axis Structural Ticks */}
        <div className="flex flex-col justify-between py-4 text-[10px] font-medium tabular-nums text-[#52605C]">
          {yAxisLabels.map((lbl, idx) => (
            <span key={`${lbl}-${idx}`}>{lbl}</span>
          ))}
        </div>

        {/* SVG Chart Viewport */}
        <div className="relative min-w-0 flex-1">
          <svg
            viewBox="0 0 720 190"
            className="h-44 w-full overflow-visible"
            role="img"
            aria-label="Progression curve container"
          >
            <defs>
              <linearGradient id="emerald-area-fill" x1="0" y1="0" x2="0" y2="1">
                <stop offset="0%" stopColor="#00E5A0" stopOpacity="0.20" />
                <stop offset="100%" stopColor="#00E5A0" stopOpacity="0.0" />
              </linearGradient>
            </defs>

            {/* Hairline Horizontal Axis Gridlines */}
            {[35, 95, 155].map((yPos) => (
              <line
                key={yPos}
                x1="20"
                y1={yPos}
                x2="700"
                y2={yPos}
                stroke="#DCE4E2"
                strokeWidth="1"
                strokeDasharray="3 3"
              />
            ))}

            {/* Animated Progression Stroke */}
            {pathData && (
              <>
                <motion.path
                  d={`${pathData} L ${nodes[nodes.length - 1].x} 175 L ${nodes[0].x} 175 Z`}
                  fill="url(#emerald-area-fill)"
                  initial={{ opacity: 0 }}
                  whileInView={{ opacity: 1 }}
                  viewport={{ once: true, amount: 0.2 }}
                  transition={{ duration: prefersReduced ? 0.1 : 0.9, delay: 0.2 }}
                />

                <motion.path
                  d={pathData}
                  fill="none"
                  stroke="#0F1715"
                  strokeWidth="2"
                  strokeLinecap="round"
                  initial={prefersReduced ? { pathLength: 1 } : { pathLength: 0 }}
                  whileInView={{ pathLength: 1 }}
                  viewport={{ once: true, amount: 0.2 }}
                  transition={{
                    duration: prefersReduced ? 0.1 : 1.15,
                    ease: [0.22, 1, 0.36, 1],
                  }}
                />
              </>
            )}

            {/* Sequential Milestone Nodes */}
            {nodes.map((node, index) => (
              <motion.g
                key={node.id}
                initial={prefersReduced ? { opacity: 0 } : { opacity: 0, scale: 0.6 }}
                whileInView={prefersReduced ? { opacity: 1 } : { opacity: 1, scale: 1 }}
                viewport={{ once: true, amount: 0.2 }}
                transition={{
                  duration: prefersReduced ? 0.1 : 0.32,
                  delay: prefersReduced ? 0 : 0.22 + index * 0.18,
                  ease: [0.22, 1, 0.36, 1],
                }}
              >
                <circle
                  cx={node.x}
                  cy={node.y}
                  r="10"
                  fill="#00E5A0"
                  fillOpacity="0.18"
                />
                <circle
                  cx={node.x}
                  cy={node.y}
                  r="5"
                  fill="#00E5A0"
                  stroke="#0F1715"
                  strokeWidth="1.5"
                />
                <text
                  x={node.x}
                  y={node.y - 16}
                  textAnchor="middle"
                  fill="#0F1715"
                  fontSize="10"
                  fontWeight="600"
                >
                  {node.label}
                </text>
              </motion.g>
            ))}
          </svg>

          {/* X-Axis Structural Ticks */}
          <div className="mt-1 flex justify-between border-t border-[#DCE4E2] px-6 pt-2 text-[10px] font-medium uppercase tracking-wider text-[#52605C]">
            {xAxisLabels.map((lbl, idx) => (
              <span key={`${lbl}-${idx}`}>{lbl}</span>
            ))}
          </div>
        </div>
      </div>
    </div>
  )
}
