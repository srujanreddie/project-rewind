import { useEffect, useState, type ReactNode } from 'react'
import { Copy, Minus, Square, X } from 'lucide-react'

export interface TitleBarProps {
  title?: string
  logoSlot?: ReactNode
}

export function TitleBar({ title = 'Application Shell', logoSlot }: TitleBarProps) {
  const [isMaximized, setIsMaximized] = useState(false)

  useEffect(() => {
    const api = window.desktopWindow
    if (!api) return

    let active = true
    void api.isMaximized().then((maximized) => {
      if (active) setIsMaximized(maximized)
    })

    const unsubscribe = api.onMaximizedChange((maximized) => {
      setIsMaximized(maximized)
    })

    return () => {
      active = false
      unsubscribe()
    }
  }, [])

  const handleMinimize = () => {
    void window.desktopWindow?.minimize()
  }

  const handleMaximize = async () => {
    if (window.desktopWindow) {
      const next = await window.desktopWindow.toggleMaximize()
      setIsMaximized(next)
    } else {
      setIsMaximized((prev) => !prev)
    }
  }

  const handleClose = () => {
    void window.desktopWindow?.close()
  }

  return (
    <header
      className="app-drag flex h-10 w-full shrink-0 items-center justify-between border-b border-[#1E2952]/12 bg-[#FFF5EC] pl-4 pr-0 text-[#1A1A1A]"
      role="banner"
    >
      {/* Left: Brand Logo Slot + App Title */}
      <div className="flex items-center gap-2.5 overflow-hidden">
        {logoSlot ?? (
          <span
            aria-hidden="true"
            className="flex h-5 w-5 shrink-0 items-center justify-center rounded-md bg-[#1E2952] text-[10px] font-bold tracking-wider text-white"
          >
            UI
          </span>
        )}
        <span className="font-editorial truncate text-[11px] text-[#1E2952]">
          {title}
        </span>
      </div>

      {/* Right: Windows-Native Caption Controls */}
      <div className="app-no-drag flex h-full items-stretch">
        <button
          type="button"
          onClick={handleMinimize}
          aria-label="Minimize window"
          title="Minimize"
          className="inline-flex h-full w-11 items-center justify-center text-[#1E2952] transition-colors hover:bg-[#1E2952]/8"
        >
          <Minus className="h-3.5 w-3.5" strokeWidth={1.75} />
        </button>

        <button
          type="button"
          onClick={handleMaximize}
          aria-label={isMaximized ? 'Restore window' : 'Maximize window'}
          title={isMaximized ? 'Restore' : 'Maximize'}
          className="inline-flex h-full w-11 items-center justify-center text-[#1E2952] transition-colors hover:bg-[#1E2952]/8"
        >
          {isMaximized ? (
            <Copy className="h-3 w-3" strokeWidth={1.75} />
          ) : (
            <Square className="h-3 w-3" strokeWidth={1.75} />
          )}
        </button>

        <button
          type="button"
          onClick={handleClose}
          aria-label="Close window"
          title="Close"
          className="inline-flex h-full w-11 items-center justify-center text-[#1E2952] transition-colors hover:bg-[#DC6336] hover:text-white"
        >
          <X className="h-3.5 w-3.5" strokeWidth={1.75} />
        </button>
      </div>
    </header>
  )
}
