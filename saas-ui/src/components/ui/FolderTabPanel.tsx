import { useState, type ReactNode } from 'react'
import { TabTransition } from '../animations/TabTransition'
import { CategoryBadgePill, MediaSlot, MintActionLink, type BadgeTone } from './Primitives'

export interface FolderTabItem {
  id: string
  tabSlot: ReactNode
  badge?: string
  badgeTone?: BadgeTone
  title: string
  descriptionSlot?: ReactNode
  actionLabel?: string
  onActionClick?: () => void
  mediaSlot?: ReactNode
}

export interface FolderTabPanelProps {
  tabs: FolderTabItem[]
  defaultActiveId?: string
  className?: string
}

export function FolderTabPanel({
  tabs,
  defaultActiveId,
  className = '',
}: FolderTabPanelProps) {
  const [activeId, setActiveId] = useState<string>(defaultActiveId ?? tabs[0]?.id ?? '')
  const activeTab = tabs.find((t) => t.id === activeId) ?? tabs[0]

  if (!activeTab) return null

  return (
    <div className={`w-full ${className}`}>
      {/* Dark Folder Tab Strip */}
      <div
        role="tablist"
        aria-label="Folder tab panel"
        className="flex items-end overflow-x-auto"
      >
        {tabs.map((tab) => {
          const isActive = tab.id === activeTab.id

          return (
            <button
              key={tab.id}
              type="button"
              role="tab"
              aria-selected={isActive}
              onClick={() => setActiveId(tab.id)}
              className={`relative flex min-w-[140px] flex-1 cursor-pointer items-center justify-center rounded-t-xl border px-5 py-4 text-xs font-semibold transition-colors ${
                isActive
                  ? 'z-10 border-[#F4F7F6] border-b-[#F4F7F6] bg-[#F4F7F6] text-[#0F1715]'
                  : 'border-white/8 border-b-transparent bg-[#121816] text-[#94A39E] hover:bg-white/6 hover:text-white'
              }`}
            >
              {tab.tabSlot}
            </button>
          )
        })}
      </div>

      {/* Connected Crisp Light Panel (#F4F7F6) */}
      <div
        role="tabpanel"
        className="-mt-px rounded-b-xl rounded-tr-xl border border-[#DCE4E2] bg-[#F4F7F6] p-6 text-[#0F1715] lg:p-10"
      >
        <TabTransition transitionKey={activeTab.id}>
          <div className="grid grid-cols-1 items-center gap-8 lg:grid-cols-12">
            <div className="space-y-4 lg:col-span-6">
              {activeTab.badge && (
                <CategoryBadgePill
                  label={activeTab.badge}
                  tone={activeTab.badgeTone ?? 'emerald'}
                  surface="light"
                />
              )}

              <h3 className="text-xl font-semibold tracking-tight text-[#0F1715] lg:text-2xl">
                {activeTab.title}
              </h3>

              {activeTab.descriptionSlot && (
                <div className="text-sm leading-relaxed text-[#52605C]">
                  {activeTab.descriptionSlot}
                </div>
              )}

              {activeTab.actionLabel && (
                <div className="pt-2">
                  <MintActionLink
                    label={activeTab.actionLabel}
                    onClick={activeTab.onActionClick}
                    surface="light"
                  />
                </div>
              )}
            </div>

            <div className="lg:col-span-6">
              <MediaSlot
                media={activeTab.mediaSlot}
                label="Connected Panel Media Slot"
                surface="light"
                aspectClassName="aspect-16/10"
              />
            </div>
          </div>
        </TabTransition>
      </div>
    </div>
  )
}
