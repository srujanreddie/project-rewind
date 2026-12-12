export interface SectionTabItem {
  id: string
  indexLabel: string
  label: string
}

export interface SectionTabBarProps {
  items: SectionTabItem[]
  activeId: string
  onSelect: (id: string) => void
  surface?: 'dark' | 'light'
  className?: string
}

export function SectionTabBar({
  items,
  activeId,
  onSelect,
  surface = 'light',
  className = '',
}: SectionTabBarProps) {
  const isDark = surface === 'dark'

  return (
    <div
      role="tablist"
      aria-label="Section switcher"
      className={`flex w-full overflow-x-auto rounded-lg border ${
        isDark
          ? 'border-white/10 bg-[#121816]'
          : 'border-[#DCE4E2] bg-white'
      } ${className}`}
    >
      {items.map((item) => {
        const isActive = item.id === activeId

        return (
          <button
            key={item.id}
            type="button"
            role="tab"
            aria-selected={isActive}
            onClick={() => onSelect(item.id)}
            className={`flex min-w-fit flex-1 cursor-pointer items-center gap-2 border-r px-4 py-3 text-left text-xs font-medium transition-colors last:border-r-0 ${
              isDark ? 'border-white/8' : 'border-[#DCE4E2]'
            } ${
              isActive
                ? isDark
                  ? 'bg-[#0A0F0D] text-[#00E5A0]'
                  : 'bg-[#EDF2F1] text-[#0F1715]'
                : isDark
                  ? 'text-[#94A39E] hover:bg-white/5 hover:text-white'
                  : 'text-[#52605C] hover:bg-[#F8FAFA] hover:text-[#0F1715]'
            }`}
          >
            <span className={isActive && isDark ? 'text-[#00E5A0]' : 'opacity-65'}>
              {item.indexLabel} /
            </span>
            <span className="truncate font-semibold">{item.label}</span>
          </button>
        )
      })}
    </div>
  )
}
