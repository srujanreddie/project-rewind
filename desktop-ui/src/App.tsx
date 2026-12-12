import { useState } from 'react'
import {
  LayoutGrid,
  Layers,
  Palette,
  PanelRight,
  SplitSquareHorizontal,
} from 'lucide-react'
import { ViewTransition } from './components/animations'
import { AppShell, type SidebarNavItem } from './components/shell'
import {
  ModalDialog,
  PrimaryPillButton,
  SlideOverDrawer,
} from './components/ui'
import {
  ComponentsShellView,
  DesignSystemView,
  LayoutGridShellView,
  OverviewShellView,
} from './views/ShellCanvasViews'

const NAV_ITEMS: SidebarNavItem[] = [
  { id: 'overview', label: 'Overview', icon: LayoutGrid },
  { id: 'components', label: 'Components', icon: Layers },
  { id: 'layouts', label: 'Layouts', icon: SplitSquareHorizontal },
  { id: 'tokens', label: 'Design System', icon: Palette },
]

export function App() {
  const [activeView, setActiveView] = useState<string>('overview')
  const [isDrawerOpen, setIsDrawerOpen] = useState(false)
  const [isModalOpen, setIsModalOpen] = useState(false)

  const handleOpenDrawer = () => setIsDrawerOpen(true)
  const handleOpenModal = () => setIsModalOpen(true)

  return (
    <>
      <AppShell
        title="Desktop Application Shell"
        navItems={NAV_ITEMS}
        activeNavId={activeView}
        onSelectNav={setActiveView}
        sidebarCtaLabel="Open Overlay"
        onSidebarCtaClick={handleOpenDrawer}
        sidebarFooterNote="1280×800 · Min 1024×700"
      >
        <ViewTransition viewKey={activeView}>
          {activeView === 'overview' && (
            <OverviewShellView
              onOpenDrawer={handleOpenDrawer}
              onOpenModal={handleOpenModal}
            />
          )}
          {activeView === 'components' && (
            <ComponentsShellView
              onOpenDrawer={handleOpenDrawer}
              onOpenModal={handleOpenModal}
            />
          )}
          {activeView === 'layouts' && <LayoutGridShellView />}
          {activeView === 'tokens' && <DesignSystemView />}
        </ViewTransition>
      </AppShell>

      <SlideOverDrawer
        isOpen={isDrawerOpen}
        onClose={() => setIsDrawerOpen(false)}
        eyebrow="Slide-Over Slot"
        title="Form & Detail Drawer"
        footerSlot={
          <div className="flex items-center justify-end gap-3">
            <PrimaryPillButton variant="outline" showArrows={false} onClick={() => setIsDrawerOpen(false)}>
              Cancel
            </PrimaryPillButton>
            <PrimaryPillButton onClick={() => setIsDrawerOpen(false)}>
              Confirm Slot
            </PrimaryPillButton>
          </div>
        }
      >
        <div className="space-y-4">
          <div className="rounded-2xl border border-[#1E2952]/12 bg-white p-5">
            <p className="font-editorial text-[10px] text-[#F0784A]">Field Slot 01</p>
            <div className="mt-2 h-10 rounded-xl border border-dashed border-[#1E2952]/25 bg-[#FFF5EC]" />
          </div>
          <div className="rounded-2xl border border-[#1E2952]/12 bg-white p-5">
            <p className="font-editorial text-[10px] text-[#F0784A]">Field Slot 02</p>
            <div className="mt-2 h-24 rounded-xl border border-dashed border-[#1E2952]/25 bg-[#FFF5EC]" />
          </div>
          <div className="flex items-center gap-3 rounded-2xl border border-white/12 bg-[#1E2952] p-5 text-xs text-white/80">
            <PanelRight className="h-4 w-4 shrink-0 text-[#FFCE8A]" />
            <span>Keyboard accessible (`Escape` closes & restores focus).</span>
          </div>
        </div>
      </SlideOverDrawer>

      <ModalDialog
        isOpen={isModalOpen}
        onClose={() => setIsModalOpen(false)}
        eyebrow="Modal Overlay Slot"
        title="Action & Detail Dialog"
        footerSlot={
          <div className="flex items-center justify-end gap-3">
            <PrimaryPillButton variant="outline" showArrows={false} onClick={() => setIsModalOpen(false)}>
              Dismiss
            </PrimaryPillButton>
            <PrimaryPillButton onClick={() => setIsModalOpen(false)}>
              Proceed
            </PrimaryPillButton>
          </div>
        }
      >
        <div className="space-y-4">
          <div className="rounded-2xl border border-[#1E2952]/12 bg-white p-5 text-sm text-[#555555]">
            Centered backdrop-blurred modal container ready for confirmation flows or focused forms.
          </div>
          <div className="h-24 rounded-xl border border-dashed border-[#1E2952]/25 bg-[#F5E6D8]" />
        </div>
      </ModalDialog>
    </>
  )
}

export default App
