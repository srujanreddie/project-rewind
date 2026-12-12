export interface HeadingSegment {
  text: string
  accent?: boolean
}

export interface AccentHeadingProps {
  segments: HeadingSegment[]
  as?: 'h1' | 'h2' | 'h3'
  surface?: 'dark' | 'light'
  className?: string
}

export function AccentHeading({
  segments,
  as = 'h2',
  surface = 'dark',
  className = '',
}: AccentHeadingProps) {
  const Tag = as
  const baseColor = surface === 'dark' ? 'text-white' : 'text-[#0F1715]'
  const accentColor = surface === 'dark' ? 'text-[#00E5A0]' : 'text-[#00CC8E]'

  return (
    <Tag className={`font-semibold tracking-tight ${baseColor} ${className}`}>
      {segments.map((seg, idx) => (
        <span key={idx} className={seg.accent ? accentColor : undefined}>
          {seg.text}
        </span>
      ))}
    </Tag>
  )
}
