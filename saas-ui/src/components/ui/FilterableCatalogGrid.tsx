import { useMemo, useState, type ReactNode } from 'react'
import { Check, ChevronDown } from 'lucide-react'
import { ScrollStaggerGrid, ScrollStaggerItem } from '../animations/ScrollStaggerGrid'
import { CategoryBadgePill, MediaSlot, MintActionLink, type BadgeTone } from './Primitives'

export interface CatalogFilterOption {
  id: string
  label: string
}

export interface CatalogSortOption {
  id: string
  label: string
}

export interface CatalogCardBadge {
  label: string
  tone?: BadgeTone
}

export interface CatalogCardItem {
  id: string
  categoryIds: string[]
  badges: CatalogCardBadge[]
  title: string
  sortOrder?: number
  mediaSlot?: ReactNode
  actionLabel?: string
  onActionClick?: () => void
}

export interface FilterableCatalogGridProps {
  filterHeading?: string
  filters: CatalogFilterOption[]
  sortOptions?: CatalogSortOption[]
  items: CatalogCardItem[]
  className?: string
}

export function FilterableCatalogGrid({
  filterHeading = 'Filter Options:',
  filters,
  sortOptions = [
    { id: 'default', label: 'Default order' },
    { id: 'alpha', label: 'Title A–Z' },
  ],
  items,
  className = '',
}: FilterableCatalogGridProps) {
  const [selectedFilters, setSelectedFilters] = useState<string[]>([])
  const [sortBy, setSortBy] = useState<string>(sortOptions[0]?.id ?? 'default')

  const toggleFilter = (id: string) => {
    setSelectedFilters((prev) =>
      prev.includes(id) ? prev.filter((item) => item !== id) : [...prev, id],
    )
  }

  const visibleItems = useMemo(() => {
    const filtered =
      selectedFilters.length === 0
        ? items
        : items.filter((item) =>
            item.categoryIds.some((c) => selectedFilters.includes(c)),
          )

    if (sortBy === 'alpha') {
      return [...filtered].sort((a, b) => a.title.localeCompare(b.title))
    }

    return [...filtered].sort((a, b) => (a.sortOrder ?? 0) - (b.sortOrder ?? 0))
  }, [items, selectedFilters, sortBy])

  return (
    <div className={`w-full ${className}`}>
      {/* Top-Right Sort Bar */}
      <div className="mb-4 flex items-center justify-between gap-4">
        <span className="text-xs text-[#94A39E]">
          {selectedFilters.length > 0
            ? `${visibleItems.length} filtered slot(s)`
            : `${visibleItems.length} catalog slot(s)`}
        </span>

        <label className="inline-flex items-center gap-2 text-xs text-[#94A39E]">
          <span>Sort by</span>
          <span className="relative inline-flex items-center">
            <select
              value={sortBy}
              onChange={(e) => setSortBy(e.target.value)}
              aria-label="Sort catalog slots"
              className="cursor-pointer appearance-none rounded-lg border border-white/10 bg-[#121816] py-1.5 pl-3 pr-8 text-xs font-medium text-white transition-colors hover:border-[#00E5A0]/50"
            >
              {sortOptions.map((opt) => (
                <option key={opt.id} value={opt.id}>
                  {opt.label}
                </option>
              ))}
            </select>
            <ChevronDown className="pointer-events-none absolute right-2.5 h-3.5 w-3.5 text-[#94A39E]" />
          </span>
        </label>
      </div>

      {/* 2-Column Layout: Filter Sidebar Left + 4-Col Card Grid Right */}
      <div className="grid grid-cols-1 gap-5 lg:grid-cols-[220px_1fr]">
        <aside
          aria-label="Catalog filters"
          className="h-fit rounded-xl border border-white/8 bg-[#121816] p-4"
        >
          <div className="mb-3 flex items-center justify-between border-b border-white/8 pb-2.5">
            <p className="text-xs font-medium text-white">{filterHeading}</p>
            {selectedFilters.length > 0 && (
              <button
                type="button"
                onClick={() => setSelectedFilters([])}
                className="cursor-pointer text-[11px] font-medium text-[#00E5A0] hover:underline"
              >
                Reset
              </button>
            )}
          </div>

          <ul className="space-y-2">
            {filters.map((filter) => {
              const checked = selectedFilters.includes(filter.id)
              return (
                <li key={filter.id}>
                  <button
                    type="button"
                    role="checkbox"
                    aria-checked={checked}
                    onClick={() => toggleFilter(filter.id)}
                    className="flex w-full cursor-pointer items-center gap-2.5 rounded-lg py-1 text-left text-xs text-[#94A39E] transition-colors hover:text-white"
                  >
                    <span
                      className={`flex h-4 w-4 shrink-0 items-center justify-center rounded border transition-colors ${
                        checked
                          ? 'border-[#00E5A0] bg-[#00E5A0] text-[#0A0F0D]'
                          : 'border-white/20 bg-transparent'
                      }`}
                    >
                      {checked && <Check className="h-3 w-3" strokeWidth={3} />}
                    </span>
                    <span className="truncate">{filter.label}</span>
                  </button>
                </li>
              )
            })}
          </ul>
        </aside>

        {visibleItems.length === 0 ? (
          <div className="flex min-h-[260px] flex-col items-center justify-center rounded-xl border border-dashed border-white/12 bg-[#121816]/60 p-8 text-center">
            <p className="text-sm font-medium text-white">No matching slots</p>
            <p className="mt-1 text-xs text-[#94A39E]">
              Clear active filter checkboxes to display all catalog slots.
            </p>
          </div>
        ) : (
          <ScrollStaggerGrid className="grid grid-cols-1 gap-4 sm:grid-cols-2 xl:grid-cols-4">
            {visibleItems.map((card) => (
              <ScrollStaggerItem key={card.id}>
                <article className="flex h-full flex-col justify-between rounded-xl border border-white/8 bg-[#121816] p-4 transition-colors hover:border-[#00E5A0]/50">
                  <div>
                    <MediaSlot
                      media={card.mediaSlot}
                      label="Card Media Slot"
                      surface="dark"
                      aspectClassName="aspect-16/10"
                      className="mb-3.5"
                    />

                    <div className="mb-2.5 flex flex-wrap gap-1.5">
                      {card.badges.map((badge, bIdx) => (
                        <CategoryBadgePill
                          key={`${badge.label}-${bIdx}`}
                          label={badge.label}
                          tone={badge.tone ?? 'neutral'}
                          surface="dark"
                        />
                      ))}
                    </div>

                    <h3 className="text-sm font-medium leading-snug text-white">
                      {card.title}
                    </h3>
                  </div>

                  <div className="mt-4 pt-2">
                    <MintActionLink
                      label={card.actionLabel ?? 'Action'}
                      onClick={card.onActionClick}
                      surface="dark"
                    />
                  </div>
                </article>
              </ScrollStaggerItem>
            ))}
          </ScrollStaggerGrid>
        )}
      </div>
    </div>
  )
}
