import { useState } from 'react'
import { RotateCcw } from 'lucide-react'
import {
  CountUp,
  FadeInStagger,
  FadeInStaggerItem,
  SkewHeading,
} from '../components/animations'
import {
  ContrastCard,
  DataTableSlot,
  EditorialBannerCard,
  InteractiveAccordionPanel,
  MediaDropzoneSlot,
  PrimaryPillButton,
  SplitViewSlot,
} from '../components/ui'

export interface ShellViewProps {
  onOpenDrawer: () => void
  onOpenModal: () => void
}

const TOKEN_SWATCHES = [
  { token: 'App Canvas', hex: '#FFF5EC', textDark: true },
  { token: 'Apricot Peach', hex: '#FFCE8A', textDark: true },
  { token: 'Deep Royal Navy', hex: '#1E2952', textDark: false },
  { token: 'Coral Orange', hex: '#F0784A', textDark: false },
  { token: 'Coral Hover', hex: '#DC6336', textDark: false },
  { token: 'Pure White', hex: '#FFFFFF', textDark: true },
] as const

export function OverviewShellView({ onOpenDrawer, onOpenModal }: ShellViewProps) {
  return (
    <div className="space-y-6">
      <EditorialBannerCard
        eyebrow="Workspace Shell Slot"
        heading="Editorial Banner Slot"
        descriptionSlot={
          <p>
            Modular hero container reserved for top-level view headings, summary descriptions,
            and primary workflow triggers.
          </p>
        }
        rightSlot={
          <div className="flex flex-wrap items-center gap-3">
            <PrimaryPillButton onClick={onOpenModal}>Open Modal</PrimaryPillButton>
            <PrimaryPillButton variant="navy" onClick={onOpenDrawer}>
              Open Drawer
            </PrimaryPillButton>
          </div>
        }
      />

      <FadeInStagger className="grid grid-cols-1 gap-5 md:grid-cols-3">
        <FadeInStaggerItem>
          <ContrastCard variant="white" eyebrow="Metric Slot 01" title="Primary Counter">
            <div className="flex items-baseline justify-between">
              <CountUp value={0} className="font-editorial text-3xl text-[#1E2952]" />
              <span className="rounded-full border border-[#1E2952]/12 bg-[#FFF5EC] px-3 py-1 text-[11px] font-medium text-[#555555]">
                Empty Slot
              </span>
            </div>
          </ContrastCard>
        </FadeInStaggerItem>

        <FadeInStaggerItem>
          <ContrastCard variant="navy" eyebrow="Metric Slot 02" title="Secondary Counter">
            <div className="flex items-baseline justify-between">
              <CountUp value={0} suffix="%" className="font-editorial text-3xl text-[#FFCE8A]" />
              <span className="rounded-full border border-white/15 bg-white/8 px-3 py-1 text-[11px] font-medium text-white/75">
                Empty Slot
              </span>
            </div>
          </ContrastCard>
        </FadeInStaggerItem>

        <FadeInStaggerItem>
          <ContrastCard variant="white" eyebrow="Metric Slot 03" title="Unbound Slot">
            <div className="flex items-baseline justify-between">
              <CountUp value={null} className="font-editorial text-3xl text-[#1E2952]" />
              <span className="rounded-full border border-[#1E2952]/12 bg-[#FFF5EC] px-3 py-1 text-[11px] font-medium text-[#555555]">
                Null Safe
              </span>
            </div>
          </ContrastCard>
        </FadeInStaggerItem>
      </FadeInStagger>

      <SplitViewSlot
        ratio="60-40"
        leftSlot={
          <ContrastCard
            variant="white"
            eyebrow="Structured Content Slot"
            title="Primary Data Panel"
            headerActionSlot={
              <PrimaryPillButton variant="outline" onClick={onOpenDrawer}>
                Inspect
              </PrimaryPillButton>
            }
          >
            <DataTableSlot columns={['Column A', 'Column B', 'Column C', 'Status']} rowCount={0} />
          </ContrastCard>
        }
        rightSlot={
          <ContrastCard variant="navy" eyebrow="Media Container" title="Preview Slot">
            <MediaDropzoneSlot
              label="Media Dropzone Slot"
              hint="Drag a local image here or click to preview"
              aspectClassName="aspect-4/3"
            />
          </ContrastCard>
        }
      />
    </div>
  )
}

export function ComponentsShellView({ onOpenDrawer, onOpenModal }: ShellViewProps) {
  return (
    <div className="space-y-6">
      <div className="flex flex-wrap items-end justify-between gap-4 border-b border-[#1E2952]/12 pb-4">
        <div>
          <p className="font-editorial text-[10px] text-[#F0784A]">Component Architecture</p>
          <SkewHeading as="h1" className="mt-1 text-xl text-[#1E2952]">
            Reusable UI Modules
          </SkewHeading>
        </div>
        <div className="flex flex-wrap gap-3">
          <PrimaryPillButton onClick={onOpenModal}>Modal Slot</PrimaryPillButton>
          <PrimaryPillButton variant="navy" onClick={onOpenDrawer}>
            Drawer Slot
          </PrimaryPillButton>
        </div>
      </div>

      <SplitViewSlot
        ratio="50-50"
        leftSlot={
          <ContrastCard variant="white" eyebrow="Light Surface" title="Elevated White Card">
            <div className="space-y-4">
              <div className="rounded-xl border border-dashed border-[#1E2952]/20 bg-[#FFF5EC] p-5 text-xs text-[#555555]">
                Primary content body slot (`#FFFFFF` container with `1px` `#1E2952/12` border).
              </div>
              <div className="flex flex-wrap gap-3">
                <PrimaryPillButton>Primary Pill</PrimaryPillButton>
                <PrimaryPillButton variant="navy">Navy Pill</PrimaryPillButton>
                <PrimaryPillButton variant="outline">Outline Pill</PrimaryPillButton>
              </div>
            </div>
          </ContrastCard>
        }
        rightSlot={
          <InteractiveAccordionPanel
            eyebrow="Expandable Rows"
            heading="Interactive Accordion Panel"
            defaultOpenId="slot-row-1"
            items={[
              {
                id: 'slot-row-1',
                title: 'Accordion Slot 01',
                meta: 'Collapsed / Open',
                contentSlot: (
                  <div className="rounded-xl border border-white/12 bg-white/5 p-4 text-xs text-white/75">
                    Structured detail slot rendered inside AnimatePresence height transition.
                  </div>
                ),
              },
              {
                id: 'slot-row-2',
                title: 'Accordion Slot 02',
                meta: 'Slot Meta',
                contentSlot: (
                  <div className="rounded-xl border border-white/12 bg-white/5 p-4 text-xs text-white/75">
                    Secondary expandable container slot with smooth cubic-bezier transition.
                  </div>
                ),
              },
              {
                id: 'slot-row-3',
                title: 'Accordion Slot 03',
                meta: 'Slot Meta',
                contentSlot: (
                  <div className="rounded-xl border border-white/12 bg-white/5 p-4 text-xs text-white/75">
                    Tertiary expandable container slot.
                  </div>
                ),
              },
            ]}
          />
        }
      />

      <ContrastCard variant="white" eyebrow="Aspect-Ratio Upload Slot" title="Media Dropzone Container">
        <MediaDropzoneSlot
          label="16:9 Local Image Dropzone"
          hint="Supports drag-and-drop or local file selection with hover scale-105 preview"
          aspectClassName="aspect-video max-h-72 w-full"
        />
      </ContrastCard>
    </div>
  )
}

export function LayoutGridShellView() {
  return (
    <div className="space-y-6">
      <div className="border-b border-[#1E2952]/12 pb-4">
        <p className="font-editorial text-[10px] text-[#F0784A]">Structural Layouts</p>
        <SkewHeading as="h1" className="mt-1 text-xl text-[#1E2952]">
          Tables & Split Containers
        </SkewHeading>
      </div>

      <ContrastCard variant="white" eyebrow="White Variant" title="Empty Data Table Slot">
        <DataTableSlot columns={['Identifier', 'Label Slot', 'Category Slot', 'Metric Slot', 'Action']} rowCount={0} />
      </ContrastCard>

      <ContrastCard variant="navy" eyebrow="Navy Variant" title="Structural Row Placeholders">
        <DataTableSlot
          variant="navy"
          columns={['Slot 01', 'Slot 02', 'Slot 03', 'Slot 04']}
          rowCount={4}
        />
      </ContrastCard>

      <SplitViewSlot
        ratio="60-40"
        leftSlot={
          <ContrastCard variant="white" eyebrow="60% Column" title="Primary Split Slot">
            <div className="flex h-36 items-center justify-center rounded-xl border border-dashed border-[#1E2952]/20 bg-[#FFF5EC] text-xs text-[#555555]">
              Left 60% structural region
            </div>
          </ContrastCard>
        }
        rightSlot={
          <ContrastCard variant="navy" eyebrow="40% Column" title="Secondary Split Slot">
            <div className="flex h-36 items-center justify-center rounded-xl border border-dashed border-white/20 bg-white/5 text-xs text-white/70">
              Right 40% structural region
            </div>
          </ContrastCard>
        }
      />
    </div>
  )
}

export function DesignSystemView() {
  const [motionReplayKey, setMotionReplayKey] = useState(0)

  return (
    <div className="space-y-6">
      <div className="flex flex-wrap items-end justify-between gap-4 border-b border-[#1E2952]/12 pb-4">
        <div>
          <p className="font-editorial text-[10px] text-[#F0784A]">Visual Foundation</p>
          <SkewHeading key={`title-${motionReplayKey}`} as="h1" className="mt-1 text-xl text-[#1E2952]">
            Design Tokens & Motion
          </SkewHeading>
        </div>

        <PrimaryPillButton
          variant="navy"
          showArrows={false}
          onClick={() => setMotionReplayKey((k) => k + 1)}
        >
          <span className="inline-flex items-center gap-2">
            <RotateCcw className="h-3.5 w-3.5" />
            Replay Motion
          </span>
        </PrimaryPillButton>
      </div>

      <FadeInStagger key={`swatches-${motionReplayKey}`} className="grid grid-cols-2 gap-4 md:grid-cols-3 lg:grid-cols-6">
        {TOKEN_SWATCHES.map((swatch) => (
          <FadeInStaggerItem key={swatch.hex}>
            <div className="overflow-hidden rounded-2xl border border-[#1E2952]/12 bg-white">
              <div
                className="flex h-20 items-end p-3"
                style={{ backgroundColor: swatch.hex }}
              >
                <span
                  className={`font-editorial text-[10px] ${
                    swatch.textDark ? 'text-[#1E2952]' : 'text-white'
                  }`}
                >
                  {swatch.hex}
                </span>
              </div>
              <div className="px-3 py-2.5">
                <p className="text-xs font-semibold text-[#1A1A1A]">{swatch.token}</p>
              </div>
            </div>
          </FadeInStaggerItem>
        ))}
      </FadeInStagger>

      <SplitViewSlot
        ratio="50-50"
        leftSlot={
          <ContrastCard variant="white" eyebrow="Typography Hierarchy" title="Display & Body Scale">
            <div className="space-y-4">
              <div className="rounded-xl bg-[#FFF5EC] p-4">
                <p className="font-editorial text-[10px] text-[#F0784A]">Display Heading</p>
                <p className="font-editorial mt-1 text-lg text-[#1E2952]">
                  Wide Tracked Uppercase Sans
                </p>
              </div>
              <div className="rounded-xl border border-[#1E2952]/12 p-4">
                <p className="text-xs font-semibold uppercase tracking-wider text-[#1E2952]">
                  UI Body & Tables
                </p>
                <p className="mt-1 text-sm text-[#555555]">
                  Clean geometric sans-serif hierarchy with `#1A1A1A` headings and `#555555` body copy.
                </p>
              </div>
            </div>
          </ContrastCard>
        }
        rightSlot={
          <ContrastCard variant="navy" eyebrow="Motion Primitives" title="CountUp & Stagger Slot">
            <div key={`counters-${motionReplayKey}`} className="grid grid-cols-2 gap-4">
              <div className="rounded-xl border border-white/12 bg-white/5 p-4">
                <p className="font-editorial text-[10px] text-[#FFCE8A]">Integer</p>
                <CountUp value={1280} className="font-editorial mt-2 block text-2xl text-white" />
              </div>
              <div className="rounded-xl border border-white/12 bg-white/5 p-4">
                <p className="font-editorial text-[10px] text-[#FFCE8A]">Decimal</p>
                <CountUp
                  value={99.4}
                  decimals={1}
                  suffix="%"
                  className="font-editorial mt-2 block text-2xl text-white"
                />
              </div>
            </div>
          </ContrastCard>
        }
      />
    </div>
  )
}
