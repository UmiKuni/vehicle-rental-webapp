import { useEffect, useRef, useState } from 'react'
import { CarFront, ChevronLeft, ChevronRight, Expand, X } from 'lucide-react'
import type { Vehicle } from '@/types/vehicle.types'

export function VehicleGallery({ vehicle }: { vehicle: Vehicle }) {
  const [failedImages, setFailedImages] = useState<Set<string>>(() => new Set())
  const images = [...new Set([vehicle.imageUrl, ...(vehicle.images ?? [])].filter((src): src is string => Boolean(src) && !failedImages.has(src as string)))]
  const [activeIndex, setActiveIndex] = useState(0)
  const [isFullscreen, setIsFullscreen] = useState(false)
  const [touchStartX, setTouchStartX] = useState<number | null>(null)
  const suppressClick = useRef(false)
  const visibleIndex = Math.min(activeIndex, Math.max(images.length - 1, 0))
  const image = images[visibleIndex]
  const markFailed = (src: string) => setFailedImages((current) => new Set(current).add(src))

  const showImage = (index: number) => setActiveIndex((index + images.length) % images.length)

  useEffect(() => {
    if (!isFullscreen || images.length === 0) return
    const closeOnEscape = (event: KeyboardEvent) => {
      if (event.key === 'Escape') setIsFullscreen(false)
      if (event.key === 'ArrowRight') setActiveIndex((index) => (index + 1) % images.length)
      if (event.key === 'ArrowLeft') setActiveIndex((index) => (index - 1 + images.length) % images.length)
    }
    window.addEventListener('keydown', closeOnEscape)
    return () => window.removeEventListener('keydown', closeOnEscape)
  }, [isFullscreen, images.length])

  const handleTouchEnd = (event: React.TouchEvent) => {
    if (touchStartX === null) return
    const delta = event.changedTouches[0].clientX - touchStartX
    if (Math.abs(delta) > 45) {
      showImage(visibleIndex + (delta < 0 ? 1 : -1))
      suppressClick.current = true
    }
    setTouchStartX(null)
  }

  if (!image) return <div className="vehicle-gallery grid place-items-center bg-muted text-muted-foreground" role="img" aria-label="No vehicle photos are available"><CarFront size={56} /><span className="sr-only">No vehicle photos are available</span></div>

  return (
    <>
      <section className="vehicle-gallery" aria-label="Vehicle photos">
        <button
          type="button"
          className="vehicle-gallery-image"
          onClick={(event) => {
            if (suppressClick.current) {
              event.preventDefault()
              suppressClick.current = false
              return
            }
            setIsFullscreen(true)
          }}
          onTouchStart={(event) => setTouchStartX(event.touches[0].clientX)}
          onTouchEnd={handleTouchEnd}
          aria-label="Open vehicle photo full screen"
        >
          <img src={image} alt={`${vehicle.name}, photo ${visibleIndex + 1}`} onError={() => markFailed(image)} />
          <span className="vehicle-gallery-expand"><Expand size={16} /> View photo</span>
        </button>
        {images.length > 1 && (
          <>
            <button type="button" className="vehicle-gallery-arrow previous" onClick={() => showImage(visibleIndex - 1)} aria-label="Previous photo"><ChevronLeft size={20} /></button>
            <button type="button" className="vehicle-gallery-arrow next" onClick={() => showImage(visibleIndex + 1)} aria-label="Next photo"><ChevronRight size={20} /></button>
            <div className="vehicle-gallery-count" aria-live="polite">{visibleIndex + 1} / {images.length}</div>
            <div className="vehicle-gallery-thumbnails" aria-label="Choose a vehicle photo">
              {images.map((src, index) => (
                <button key={`${src}-${index}`} type="button" onClick={() => showImage(index)} className={index === visibleIndex ? 'active' : ''} aria-label={`Show photo ${index + 1}`} aria-pressed={index === visibleIndex}>
                  <img src={src} alt="" onError={() => markFailed(src)} />
                </button>
              ))}
            </div>
          </>
        )}
        {images.length === 1 && <div className="vehicle-gallery-count">1 / 1</div>}
      </section>

      {isFullscreen && (
        <div className="vehicle-gallery-lightbox" role="dialog" aria-modal="true" aria-label="Vehicle photo viewer" onClick={() => setIsFullscreen(false)}>
          <button type="button" className="vehicle-gallery-close" onClick={() => setIsFullscreen(false)} aria-label="Close photo viewer"><X size={22} /></button>
          <img src={image} alt={`${vehicle.name}, photo ${visibleIndex + 1}`} onError={() => markFailed(image)} onClick={(event) => event.stopPropagation()} />
          {images.length > 1 && (
            <>
              <button type="button" className="vehicle-gallery-arrow previous" onClick={(event) => { event.stopPropagation(); showImage(visibleIndex - 1) }} aria-label="Previous photo"><ChevronLeft size={24} /></button>
              <button type="button" className="vehicle-gallery-arrow next" onClick={(event) => { event.stopPropagation(); showImage(visibleIndex + 1) }} aria-label="Next photo"><ChevronRight size={24} /></button>
            </>
          )}
          <span className="vehicle-gallery-count">{visibleIndex + 1} / {images.length}</span>
        </div>
      )}
    </>
  )
}
