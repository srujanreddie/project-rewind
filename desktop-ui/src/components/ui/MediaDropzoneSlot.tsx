import { useEffect, useId, useRef, useState, type ChangeEvent, type DragEvent } from 'react'
import { ImagePlus, Trash2 } from 'lucide-react'

export interface MediaDropzoneSlotProps {
  label?: string
  hint?: string
  aspectClassName?: string
  className?: string
  onFileSelected?: (file: File | null) => void
}

export function MediaDropzoneSlot({
  label = 'Local Media Slot',
  hint = 'Drop a local image or click to browse',
  aspectClassName = 'aspect-video',
  className = '',
  onFileSelected,
}: MediaDropzoneSlotProps) {
  const inputId = useId()
  const inputRef = useRef<HTMLInputElement>(null)
  const [isDragging, setIsDragging] = useState(false)
  const [previewUrl, setPreviewUrl] = useState<string | null>(null)
  const [fileName, setFileName] = useState<string | null>(null)

  useEffect(() => {
    return () => {
      if (previewUrl) URL.revokeObjectURL(previewUrl)
    }
  }, [previewUrl])

  const acceptFile = (file: File | null) => {
    if (previewUrl) URL.revokeObjectURL(previewUrl)

    if (!file || !file.type.startsWith('image/')) {
      setPreviewUrl(null)
      setFileName(null)
      onFileSelected?.(null)
      return
    }

    const nextUrl = URL.createObjectURL(file)
    setPreviewUrl(nextUrl)
    setFileName(file.name)
    onFileSelected?.(file)
  }

  const handleChange = (e: ChangeEvent<HTMLInputElement>) => {
    const file = e.target.files?.[0] ?? null
    acceptFile(file)
  }

  const handleDrop = (e: DragEvent<HTMLDivElement>) => {
    e.preventDefault()
    setIsDragging(false)
    const file = e.dataTransfer.files?.[0] ?? null
    acceptFile(file)
  }

  const clearPreview = () => {
    if (inputRef.current) inputRef.current.value = ''
    acceptFile(null)
  }

  return (
    <div
      onDragOver={(e) => {
        e.preventDefault()
        setIsDragging(true)
      }}
      onDragLeave={() => setIsDragging(false)}
      onDrop={handleDrop}
      className={`group relative overflow-hidden rounded-xl border border-dashed bg-[#F5E6D8] transition-colors ${
        isDragging ? 'border-[#F0784A] bg-[#FFCE8A]/35' : 'border-[#1E2952]/30'
      } ${aspectClassName} ${className}`}
    >
      <input
        ref={inputRef}
        id={inputId}
        type="file"
        accept="image/*"
        onChange={handleChange}
        className="sr-only"
      />

      {previewUrl ? (
        <div className="relative h-full w-full overflow-hidden">
          <img
            src={previewUrl}
            alt={fileName ?? 'Selected local preview'}
            className="h-full w-full object-cover transition-transform duration-500 ease-out group-hover:scale-105"
          />
          <div className="absolute inset-x-0 bottom-0 flex items-center justify-between gap-2 bg-[#1E2952]/85 px-3 py-2 text-xs text-white backdrop-blur-xs">
            <span className="truncate">{fileName}</span>
            <button
              type="button"
              onClick={clearPreview}
              aria-label="Clear preview image"
              className="inline-flex cursor-pointer items-center gap-1 rounded-full bg-white/12 px-2.5 py-1 text-[11px] font-medium hover:bg-[#F0784A]"
            >
              <Trash2 className="h-3 w-3" />
              Clear
            </button>
          </div>
        </div>
      ) : (
        <label
          htmlFor={inputId}
          className="flex h-full w-full cursor-pointer flex-col items-center justify-center gap-2 p-6 text-center"
        >
          <span className="flex h-11 w-11 items-center justify-center rounded-full border border-[#1E2952]/15 bg-white text-[#1E2952] transition-transform duration-200 group-hover:scale-105">
            <ImagePlus className="h-5 w-5" strokeWidth={1.75} />
          </span>
          <span className="font-editorial text-[11px] text-[#1E2952]">{label}</span>
          <span className="text-xs text-[#555555]">{hint}</span>
        </label>
      )}
    </div>
  )
}
