import { useState } from 'react'
import {
  Activity,
  Box,
  Cpu,
  Database,
  GitBranch,
  Layers,
  ShieldCheck,
  Terminal,
} from 'lucide-react'
import {
  AccentHeading,
  SectionEyebrow,
  SectionTabBar,
  TopNavBar,
  type SectionTabItem,
  type TopNavLink,
} from './components/shell'
import {
  AsymmetricEditorialGrid,
  FeatureCapabilityGrid,
  FilterableCatalogGrid,
  FolderTabPanel,
  InteractiveProcessFlowchart,
  PlanSwitcher,
  SplitBentoMetricCard,
  type CapabilityCardItem,
  type CatalogCardItem,
  type CatalogFilterOption,
  type EditorialPageSlide,
  type FolderTabItem,
  type PlanTierCardItem,
  type ProcessNodeItem,
} from './components/ui'

const TOP_NAV_LINKS: TopNavLink[] = [
  {
    id: 'group-a',
    label: 'Nav Group A',
    hasDropdown: true,
    dropdownItems: [
      { id: 'slot-a1', label: 'Sub-Route 01' },
      { id: 'slot-a2', label: 'Sub-Route 02' },
    ],
  },
  { id: 'group-b', label: 'Nav Link B' },
  {
    id: 'group-c',
    label: 'Nav Group C',
    hasDropdown: true,
    dropdownItems: [
      { id: 'slot-c1', label: 'Sub-Route 03' },
      { id: 'slot-c2', label: 'Sub-Route 04' },
    ],
  },
]

const SECTION_TABS: SectionTabItem[] = [
  { id: 'sec-a', indexLabel: '01', label: 'Tab A' },
  { id: 'sec-b', indexLabel: '02', label: 'Tab B' },
  { id: 'sec-c', indexLabel: '03', label: 'Tab C' },
]

const CAPABILITY_SLOTS: CapabilityCardItem[] = [
  {
    id: 'cap-1',
    icon: <Cpu className="h-5 w-5" strokeWidth={1.75} />,
    title: 'Capability Slot 01',
    descriptionSlot: 'Compact capability description slot.',
  },
  {
    id: 'cap-2',
    icon: <Box className="h-5 w-5" strokeWidth={1.75} />,
    title: 'Capability Slot 02',
    descriptionSlot: 'Compact capability description slot.',
  },
  {
    id: 'cap-3',
    icon: <GitBranch className="h-5 w-5" strokeWidth={1.75} />,
    title: 'Capability Slot 03',
    descriptionSlot: 'Compact capability description slot.',
  },
  {
    id: 'cap-4',
    icon: <Database className="h-5 w-5" strokeWidth={1.75} />,
    title: 'Capability Slot 04',
    descriptionSlot: 'Compact capability description slot.',
  },
]

const FOLDER_TABS: FolderTabItem[] = [
  {
    id: 'folder-1',
    tabSlot: <span>TAB SLOT 01</span>,
    badge: 'Category A',
    badgeTone: 'emerald',
    title: 'Folder Tab Content Slot 01',
    descriptionSlot:
      'Clean structural split panel seamlessly merged with the active light folder tab.',
    actionLabel: 'Action',
  },
  {
    id: 'folder-2',
    tabSlot: <span>TAB SLOT 02</span>,
    badge: 'Category B',
    badgeTone: 'sky',
    title: 'Folder Tab Content Slot 02',
    descriptionSlot:
      'Secondary connected panel slot animated via AnimatePresence horizontal crossfade.',
    actionLabel: 'Action',
  },
  {
    id: 'folder-3',
    tabSlot: <span>TAB SLOT 03</span>,
    badge: 'Category C',
    badgeTone: 'violet',
    title: 'Folder Tab Content Slot 03',
    descriptionSlot:
      'Tertiary connected panel slot with typed left metadata and right media frame.',
    actionLabel: 'Action',
  },
]

const FILTER_OPTIONS: CatalogFilterOption[] = [
  { id: 'cat-a', label: 'Filter Option A' },
  { id: 'cat-b', label: 'Filter Option B' },
  { id: 'cat-c', label: 'Filter Option C' },
  { id: 'cat-d', label: 'Filter Option D' },
]

const CATALOG_SLOTS: CatalogCardItem[] = [
  {
    id: 'cat-card-1',
    categoryIds: ['cat-a'],
    badges: [
      { label: 'Tier A', tone: 'neutral' },
      { label: 'Tag 01', tone: 'emerald' },
    ],
    title: 'Catalog Card Slot 01',
    sortOrder: 1,
  },
  {
    id: 'cat-card-2',
    categoryIds: ['cat-b'],
    badges: [
      { label: 'Tier B', tone: 'neutral' },
      { label: 'Tag 02', tone: 'sky' },
    ],
    title: 'Catalog Card Slot 02',
    sortOrder: 2,
  },
  {
    id: 'cat-card-3',
    categoryIds: ['cat-c'],
    badges: [
      { label: 'Tier A', tone: 'neutral' },
      { label: 'Tag 03', tone: 'amber' },
    ],
    title: 'Catalog Card Slot 03',
    sortOrder: 3,
  },
  {
    id: 'cat-card-4',
    categoryIds: ['cat-d'],
    badges: [
      { label: 'Tier C', tone: 'neutral' },
      { label: 'Tag 04', tone: 'violet' },
    ],
    title: 'Catalog Card Slot 04',
    sortOrder: 4,
  },
]

const PROCESS_NODES: ProcessNodeItem[] = [
  {
    id: 'node-1',
    stepLabel: 'Step Node 01',
    tier: 0,
    icon: <Terminal className="h-4 w-4" />,
    detailSlot: 'Structural detail panel slot bound to Process Step 01.',
  },
  {
    id: 'node-2',
    stepLabel: 'Step Node 02',
    tier: 1,
    icon: <Layers className="h-4 w-4" />,
    detailSlot: 'Structural detail panel slot bound to Process Step 02.',
  },
  {
    id: 'node-3',
    stepLabel: 'Step Node 03',
    tier: 2,
    icon: <Activity className="h-4 w-4" />,
    detailSlot: 'Structural detail panel slot bound to Process Step 03.',
  },
  {
    id: 'node-4',
    stepLabel: 'Step Node 04',
    tier: 3,
    icon: <ShieldCheck className="h-4 w-4" />,
    detailSlot: 'Structural detail panel slot bound to Process Step 04.',
  },
]

const EDITORIAL_SLIDES: EditorialPageSlide[] = [
  {
    id: 'slide-1',
    featured: {
      id: 'ed-feat-1',
      categoryLabel: 'Category Slot',
      title: 'Featured Editorial Card Slot',
      metaSlot: 'Metadata Slot · 00',
    },
    secondary: [
      {
        id: 'ed-sec-1',
        categoryLabel: 'Tag A',
        title: 'Compact Editorial Slot 01',
        metaSlot: 'Metadata Slot',
      },
      {
        id: 'ed-sec-2',
        categoryLabel: 'Tag B',
        title: 'Compact Editorial Slot 02',
        metaSlot: 'Metadata Slot',
      },
      {
        id: 'ed-sec-3',
        categoryLabel: 'Tag C',
        title: 'Compact Editorial Slot 03',
        metaSlot: 'Metadata Slot',
      },
    ],
  },
  {
    id: 'slide-2',
    featured: {
      id: 'ed-feat-2',
      categoryLabel: 'Category Slot',
      title: 'Featured Editorial Card Slot (Page 02)',
      metaSlot: 'Metadata Slot · 00',
    },
    secondary: [
      {
        id: 'ed-sec-4',
        categoryLabel: 'Tag D',
        title: 'Compact Editorial Slot 04',
        metaSlot: 'Metadata Slot',
      },
      {
        id: 'ed-sec-5',
        categoryLabel: 'Tag E',
        title: 'Compact Editorial Slot 05',
        metaSlot: 'Metadata Slot',
      },
      {
        id: 'ed-sec-6',
        categoryLabel: 'Tag F',
        title: 'Compact Editorial Slot 06',
        metaSlot: 'Metadata Slot',
      },
    ],
  },
]

const PLAN_SLOTS: PlanTierCardItem[] = [
  {
    id: 'plan-1',
    name: 'Tier Slot 01',
    summarySlot: 'Compact plan summary text slot.',
    priceOptionA: '-- / A',
    priceOptionB: '-- / B',
    priceSubtextSlot: 'Billing note slot',
    ctaLabel: 'Action Slot',
    featureHeading: 'Included Slots',
    featureSlots: ['Feature row slot 01', 'Feature row slot 02', 'Feature row slot 03'],
  },
  {
    id: 'plan-2',
    name: 'Tier Slot 02',
    summarySlot: 'Compact plan summary text slot.',
    priceOptionA: '-- / A',
    priceOptionB: '-- / B',
    priceSubtextSlot: 'Billing note slot',
    featuredBadge: 'FEATURED',
    ctaLabel: 'Primary Slot',
    featureHeading: 'Included Slots',
    featureSlots: ['Feature row slot 01', 'Feature row slot 02', 'Feature row slot 03'],
  },
  {
    id: 'plan-3',
    name: 'Tier Slot 03',
    summarySlot: 'Compact plan summary text slot.',
    priceOptionA: '-- / A',
    priceOptionB: '-- / B',
    priceSubtextSlot: 'Billing note slot',
    ctaLabel: 'Action Slot',
    featureHeading: 'Included Slots',
    featureSlots: ['Feature row slot 01', 'Feature row slot 02', 'Feature row slot 03'],
  },
]

export function App() {
  const [activeNavId, setActiveNavId] = useState('group-a')
  const [activeSectionTab, setActiveSectionTab] = useState('sec-a')

  return (
    <div className="min-h-screen bg-[#0A0F0D] text-white">
      <TopNavBar
        links={TOP_NAV_LINKS}
        activeLinkId={activeNavId}
        onSelectLink={setActiveNavId}
        ctaLabel="Action CTA"
        surface="dark"
      />

      {/* Dark Section 01: Process Flowchart + Filterable Catalog */}
      <section className="bg-obsidian-grid border-b border-white/8 py-14 lg:py-20">
        <div className="mx-auto max-w-7xl space-y-16 px-5 lg:px-8">
          <div className="space-y-8">
            <div className="text-center">
              <SectionEyebrow index="01" label="Process Diagram Architecture" surface="dark" />
              <AccentHeading
                as="h1"
                surface="dark"
                className="mx-auto mt-3 max-w-2xl text-3xl lg:text-4xl"
                segments={[
                  { text: 'Interactive ' },
                  { text: 'node progression', accent: true },
                  { text: ' architecture' },
                ]}
              />
            </div>

            <InteractiveProcessFlowchart nodes={PROCESS_NODES} defaultActiveId="node-2" />
          </div>

          <div className="space-y-6">
            <div>
              <SectionEyebrow index="02" label="Filterable Catalog Architecture" surface="dark" />
              <AccentHeading
                as="h2"
                surface="dark"
                className="mt-2 text-2xl lg:text-3xl"
                segments={[
                  { text: 'Structured ' },
                  { text: 'catalog grid', accent: true },
                  { text: ' slot' },
                ]}
              />
            </div>

            <FilterableCatalogGrid filters={FILTER_OPTIONS} items={CATALOG_SLOTS} />
          </div>
        </div>
      </section>

      {/* Light Section 02: Section Tab Bar + Capabilities + Split Bento */}
      <section className="border-b border-[#DCE4E2] bg-[#F8FAFA] py-14 text-[#0F1715] lg:py-20">
        <div className="mx-auto max-w-7xl space-y-14 px-5 lg:px-8">
          <SectionTabBar
            items={SECTION_TABS}
            activeId={activeSectionTab}
            onSelect={setActiveSectionTab}
            surface="light"
          />

          <div className="space-y-6">
            <SectionEyebrow index="03" label="Capability Grid" surface="light" />
            <AccentHeading
              as="h2"
              surface="light"
              className="text-2xl lg:text-3xl"
              segments={[
                { text: '4-Column ' },
                { text: 'capability matrix', accent: true },
              ]}
            />
            <FeatureCapabilityGrid items={CAPABILITY_SLOTS} variant="light" />
          </div>

          <div className="space-y-6">
            <SectionEyebrow index="04" label="Split Bento & Curve" surface="light" />
            <SplitBentoMetricCard
              eyebrowSlot={
                <SectionEyebrow index="04" label="Metrics Container" surface="light" />
              }
              heading={
                <AccentHeading
                  as="h2"
                  surface="light"
                  className="text-2xl lg:text-3xl"
                  segments={[
                    { text: 'Hairline ' },
                    { text: 'bento stat', accent: true },
                    { text: ' & progression curve' },
                  ]}
                />
              }
              introDescriptionSlot="Introductory slot beside a 2×2 KPI stat grid and animated SVG axis progression."
              ctaLabel="Action CTA"
              stats={[
                {
                  id: 's1',
                  icon: <Activity className="h-4 w-4" />,
                  valueSlot: '--',
                  descriptionSlot: 'KPI slot 01 label',
                },
                {
                  id: 's2',
                  icon: <Cpu className="h-4 w-4" />,
                  valueSlot: '0%',
                  descriptionSlot: 'KPI slot 02 label',
                },
                {
                  id: 's3',
                  icon: <Database className="h-4 w-4" />,
                  valueSlot: '00',
                  descriptionSlot: 'KPI slot 03 label',
                },
                {
                  id: 's4',
                  icon: <ShieldCheck className="h-4 w-4" />,
                  valueSlot: '--',
                  descriptionSlot: 'KPI slot 04 label',
                },
              ]}
            />
          </div>
        </div>
      </section>

      {/* Dark Section 03: Folder Tabs + Asymmetric Editorial + Plan Switcher */}
      <section className="bg-obsidian-grid py-14 lg:py-20">
        <div className="mx-auto max-w-7xl space-y-16 px-5 lg:px-8">
          <div className="space-y-6">
            <SectionEyebrow index="05" label="Connected Folder Panel" surface="dark" />
            <AccentHeading
              as="h2"
              surface="dark"
              className="text-2xl lg:text-3xl"
              segments={[
                { text: 'Folder-style ' },
                { text: 'tab panel', accent: true },
              ]}
            />
            <FolderTabPanel tabs={FOLDER_TABS} />
          </div>

          <div className="space-y-6">
            <SectionEyebrow index="06" label="Asymmetric Editorial Grid" surface="dark" />
            <AsymmetricEditorialGrid slides={EDITORIAL_SLIDES} surface="dark" />
          </div>

          <div className="space-y-6">
            <div className="text-center">
              <SectionEyebrow index="07" label="Plan Architecture" surface="dark" />
              <AccentHeading
                as="h2"
                surface="dark"
                className="mt-2 text-2xl lg:text-3xl"
                segments={[
                  { text: 'Modular ' },
                  { text: 'plan switcher', accent: true },
                ]}
              />
            </div>

            <PlanSwitcher plans={PLAN_SLOTS} />
          </div>
        </div>
      </section>
    </div>
  )
}

export default App
