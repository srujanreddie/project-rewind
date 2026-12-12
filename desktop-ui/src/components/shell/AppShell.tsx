import { useCallback, useEffect, useRef, useState, type ReactNode } from 'react'
import { Sidebar, type SidebarNavItem } from './Sidebar'
import { TitleBar } from './TitleBar'
import { ScrollToTopFab } from '../ui/ScrollToTopFab'

export interface AppShellProps {
  title?: string
  titleLogoSlot?: ReactNode
  brandSlot?: ReactNode
  navItems: SidebarNavItem[]
  activeNavId: string
  onSelectNav: (id: string) => void
  sidebarCtaLabel?: string
  onSidebarCtaClick?: () => void
  sidebarFooterNote?: string
  children: ReactNode
}

export function AppShell({
  title,
  titleLogoSlot,
  brandSlot,
  navItems,
  activeNavId,
  onSelectNav,
  sidebarCtaLabel,
  onSidebarCtaClick,
  sidebarFooterNote,
  children,
}: AppShellProps) {
  const scrollRef = useRef<HTMLDivElement>(null)
  const [showScrollTop, setShowScrollTop] = useState(false)

  const handleScroll = useCallback(() => {
    const el = scrollRef.current
    if (!el) return
    setShowScrollTop(el.scrollTop > 160)
  }, [])

  // Reset scroll to top on view switch cleanly
  useEffect(() => {
    scrollRef.current?.scrollTo({ top: 0, behavior: 'auto' })
    setShowScrollTop(false)
  }, [activeNavId])

  const scrollToTop = () => {
    scrollRef.current?.scrollTo({ top: 0, behavior: 'smooth' })
  }

  return (
    <div className="flex h-screen w-screen flex-col overflow-hidden bg-[#FFF5EC] text-[#1A1A1A]">
      <TitleBar title={title} logoSlot={titleLogoSlot} />

      <div className="flex min-h-0 flex-1 overflow-hidden">
        <Sidebar
          items={navItems}
          activeId={activeNavId}
          onSelect={onSelectNav}
          brandSlot={brandSlot}
          ctaLabel={sidebarCtaLabel}
          onCtaClick={onSidebarCtaClick}
          footerNote={sidebarFooterNote}
        />

        <div className="relative flex min-w-0 flex-1 flex-col overflow-hidden bg-[#FFF5EC]">
          <main
            ref={scrollRef}
            onScroll={handleScroll}
            className="editorial-scroll flex-1 overflow-y-auto px-6 py-6 lg:px-10 lg:py-8"
          >
            <div className="mx-auto w-full max-w-6xl">{children}</div>
          </main>

          <ScrollToTopFab visible={showScrollTop} onClick={scrollToTop} />
        </div>
      </div>
    </div>
  )
}
