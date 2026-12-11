import { useRef, useState } from 'react'
import { useQuery } from '@tanstack/react-query'
import { Filter, MapPin, RotateCcw, Search, SlidersHorizontal } from 'lucide-react'
import type { VehicleFilterParams } from '@/types/vehicle.types'
import { ownerApi } from '@/features/owner/api/owner.api'
import { Dialog, DialogContent, DialogHeader, DialogTitle } from '@/shared/components/ui/Dialog'

interface VehicleFilterBarProps {
  location: string
  onLocate: () => Promise<boolean>
  onManualLocation: (latitude: number, longitude: number) => void
  locating: boolean
  filters: VehicleFilterParams
  onApply: (filters: VehicleFilterParams) => void
}

const fieldClass = 'h-11 w-full rounded-xl border border-border bg-background px-3 text-sm text-foreground outline-none focus:border-teal-600 focus:ring-2 focus:ring-teal-600/15'
const fieldLabel = 'mb-1.5 block text-xs font-semibold text-foreground'

export function VehicleFilterBar({ location, onLocate, onManualLocation, locating, filters, onApply }: VehicleFilterBarProps) {
  const filterTitleRef = useRef<HTMLSpanElement>(null)
  const locationTitleRef = useRef<HTMLSpanElement>(null)
  const [filterOpen, setFilterOpen] = useState(false)
  const [locationOpen, setLocationOpen] = useState(false)
  const [draft, setDraft] = useState<VehicleFilterParams>(filters)
  const [latitudeText, setLatitudeText] = useState('')
  const [longitudeText, setLongitudeText] = useState('')
  const [locationError, setLocationError] = useState('')
  const query = filters.search ?? ''
  const invalidPriceRange = draft.minPrice != null && draft.maxPrice != null && draft.minPrice > draft.maxPrice
  const invalidRadius = draft.radiusKm != null && (!Number.isInteger(draft.radiusKm) || draft.radiusKm < 0 || draft.radiusKm > 50)
  const coordinatePattern = /^-?(?:\d+(?:[.,]\d*)?|[.,]\d+)$/
  const latitude = Number(latitudeText.trim().replace(',', '.'))
  const longitude = Number(longitudeText.trim().replace(',', '.'))
  const validCoordinates = coordinatePattern.test(latitudeText.trim()) && coordinatePattern.test(longitudeText.trim())
    && Number.isFinite(latitude) && Number.isFinite(longitude)
    && latitude >= -90 && latitude <= 90 && longitude >= -180 && longitude <= 180

  const brands = useQuery({
    queryKey: ['owner', 'fleet-brands', draft.vehicleType ?? 'ALL'],
    queryFn: () => ownerApi.getBrands(draft.vehicleType === 'ALL' ? undefined : draft.vehicleType),
    enabled: filterOpen,
    staleTime: 5 * 60 * 1000,
  })
  const selectedBrandId = brands.data?.find((brand) => brand.name === draft.brand)?.brandId
  const models = useQuery({
    queryKey: ['owner', 'fleet-models', selectedBrandId, draft.vehicleType ?? 'ALL'],
    queryFn: () => ownerApi.getModels(selectedBrandId, draft.vehicleType === 'ALL' ? undefined : draft.vehicleType),
    enabled: filterOpen && !!selectedBrandId,
    staleTime: 5 * 60 * 1000,
  })

  const update = <K extends keyof VehicleFilterParams>(key: K, value: VehicleFilterParams[K]) => setDraft((prev) => ({ ...prev, [key]: value }))

  const submit = (event: React.FormEvent) => {
    event.preventDefault()
    if (invalidPriceRange || invalidRadius) return
    onApply({ ...draft, radiusKm: draft.radiusKm ?? 25, search: query.trim() || undefined })
    setFilterOpen(false)
  }

  const clearFilters = () => {
    const cleared: VehicleFilterParams = {
      latitude: filters.latitude,
      longitude: filters.longitude,
      radiusKm: 25,
      vehicleType: 'ALL',
      transmission: 'ALL',
      pickupAt: filters.pickupAt,
      returnAt: filters.returnAt,
    }
    setDraft(cleared)
    onApply(cleared)
  }

  const openLocationDialog = () => {
    setLatitudeText(filters.latitude?.toString() ?? '')
    setLongitudeText(filters.longitude?.toString() ?? '')
    setLocationError('')
    setLocationOpen(true)
  }

  const handleCurrentLocation = async () => {
    setLocationError('')
    if (await onLocate()) setLocationOpen(false)
    else setLocationError('Location is unavailable. Check device permissions or enter coordinates manually.')
  }

  const handleManualLocation = (event: React.FormEvent) => {
    event.preventDefault()
    if (!validCoordinates) return
    onManualLocation(latitude, longitude)
    setLocationOpen(false)
  }

  return (
    <>
      <div className="search-toolbar">
        <div className="search-location">
          <button type="button" className="search-location-trigger" onClick={openLocationDialog} aria-label="Choose search location" title="Choose search location">
            <MapPin size={19} className="search-location-icon" />
          </button>
          <span className="search-location-copy"><small>Your Location</small><input value={location} readOnly aria-label="Search area" /></span>
        </div>
        <button type="button" className="filter-open-button" onClick={() => { setDraft(filters); setFilterOpen(true) }} aria-label="Open search filters"><SlidersHorizontal size={17} /><span>Filters</span></button>
      </div>
      <div className="search-query-row"><Search size={16} /><input value={query} onChange={(event) => { const value = event.target.value; onApply({ ...filters, search: value.trim() || undefined }) }} placeholder="Search vehicles or brands" aria-label="Search vehicles or brands" />{query && <button type="button" onClick={() => onApply({ ...filters, search: undefined })}>Clear</button>}</div>

      <Dialog open={filterOpen} onOpenChange={setFilterOpen}>
        <DialogContent className="vehicle-filter-dialog" onOpenAutoFocus={(event) => {
          event.preventDefault()
          filterTitleRef.current?.focus()
        }}>
          <DialogHeader>
            <DialogTitle className="sr-only">Search preferences</DialogTitle>
            <span ref={filterTitleRef} tabIndex={-1} className="filter-dialog-kicker"><Filter size={14} /> SEARCH PREFERENCES</span>
          </DialogHeader>
          <form onSubmit={submit} className="filter-form">
            <div className="filter-date-grid">
              <label><span className={fieldLabel}>Vehicle type</span><select className={fieldClass} value={draft.vehicleType ?? 'ALL'} onChange={(event) => setDraft((current) => ({ ...current, vehicleType: event.target.value as VehicleFilterParams['vehicleType'], brand: undefined, model: undefined, seats: undefined }))}>
                <option value="ALL">All vehicles</option>
                <option value="Car">Cars</option>
                <option value="Motorbike">Motorbikes</option>
              </select></label>
              <label><span className={fieldLabel}>Radius (km)</span><input className={fieldClass} type="number" min="0" max="50" step="1" inputMode="numeric" value={draft.radiusKm ?? ''} onChange={(event) => update('radiusKm', event.target.value === '' ? undefined : Number(event.target.value))} /></label>
            </div>
            <div className="filter-date-grid">
              <label><span className={fieldLabel}>Brands</span><select className={fieldClass} value={draft.brand ?? ''} onChange={(event) => setDraft((current) => ({ ...current, brand: event.target.value || undefined, model: undefined }))} disabled={brands.isPending || brands.isError}>
                <option value="">All brands</option>
                {(brands.data ?? []).map((brand) => <option key={brand.brandId} value={brand.name}>{brand.name}</option>)}
              </select></label>
              <label><span className={fieldLabel}>Models</span><select className={fieldClass} value={draft.model ?? ''} onChange={(event) => update('model', event.target.value || undefined)} disabled={!selectedBrandId || models.isPending || models.isError}>
                <option value="">{!selectedBrandId ? 'Choose a brand first' : 'All models'}</option>
                {(models.data ?? []).map((model) => <option key={model.modelId} value={model.name}>{model.name}</option>)}
              </select></label>
            </div>
            {(brands.isError || models.isError) && <p role="alert" className="text-xs text-destructive">Could not load vehicle brands or models. <button type="button" className="underline" onClick={() => { void brands.refetch(); if (selectedBrandId) void models.refetch() }}>Retry</button></p>}
            <div className="filter-date-grid"><label><span className={fieldLabel}>Min price (VND / day)</span><input className={fieldClass} type="number" min="0" step="50000" value={draft.minPrice ?? ''} onChange={(e) => update('minPrice', e.target.value ? Number(e.target.value) : undefined)} placeholder="No minimum" /></label><label><span className={fieldLabel}>Max price (VND / day)</span><input className={fieldClass} type="number" min="0" step="50000" value={draft.maxPrice ?? ''} onChange={(e) => update('maxPrice', e.target.value ? Number(e.target.value) : undefined)} placeholder="No maximum" /></label></div>
            <div className="filter-date-grid"><label><span className={fieldLabel}>Seats</span><select className={fieldClass} value={draft.seats ?? ''} onChange={(e) => update('seats', e.target.value ? Number(e.target.value) : undefined)}><option value="">Any</option>{Array.from({ length: draft.vehicleType === 'Motorbike' ? 2 : 16 }, (_, index) => index + 1).filter((n) => draft.vehicleType !== 'Car' || n >= 2).map((n) => <option key={n} value={n}>{n} seats</option>)}</select></label><label><span className={fieldLabel}>Transmission</span><select className={fieldClass} value={draft.transmission ?? 'ALL'} onChange={(e) => update('transmission', e.target.value as VehicleFilterParams['transmission'])}><option value="ALL">Any</option><option value="AUTOMATIC">Automatic</option><option value="MANUAL">Manual</option></select></label></div>
            {invalidPriceRange && <p role="alert" className="text-xs text-destructive">Minimum price must not exceed maximum price.</p>}
            {invalidRadius && <p role="alert" className="text-xs text-destructive">Radius must be a whole number from 0 to 50 km.</p>}
            <div className="filter-form-footer"><button type="button" className="filter-reset" onClick={clearFilters}><RotateCcw size={15} /> Clear filters</button><button type="submit" className="filter-submit" disabled={invalidPriceRange || invalidRadius}><Filter size={15} /> Show results</button></div>
          </form>
        </DialogContent>
      </Dialog>

      <Dialog open={locationOpen} onOpenChange={setLocationOpen}>
        <DialogContent className="vehicle-filter-dialog" onOpenAutoFocus={(event) => {
          event.preventDefault()
          locationTitleRef.current?.focus()
        }}>
          <DialogHeader>
            <DialogTitle className="sr-only">Choose search location</DialogTitle>
            <span ref={locationTitleRef} tabIndex={-1} className="filter-dialog-kicker"><MapPin size={14} /> SEARCH LOCATION</span>
          </DialogHeader>
          <form onSubmit={handleManualLocation} className="filter-form">
            <div className="filter-date-grid">
              <label><span className={fieldLabel}>Latitude</span><input className={fieldClass} type="text" inputMode="decimal" autoComplete="off" spellCheck={false} value={latitudeText} onChange={(event) => setLatitudeText(event.target.value)} placeholder="10.7769" /></label>
              <label><span className={fieldLabel}>Longitude</span><input className={fieldClass} type="text" inputMode="decimal" autoComplete="off" spellCheck={false} value={longitudeText} onChange={(event) => setLongitudeText(event.target.value)} placeholder="106.7009" /></label>
            </div>
            {locationError && <p role="alert" className="text-xs text-destructive">{locationError}</p>}
            <div className="filter-form-footer">
              <button type="submit" className="filter-reset" disabled={!validCoordinates}>Enter manually</button>
              <button type="button" className="filter-submit" disabled={locating} onClick={() => { void handleCurrentLocation() }}><MapPin size={15} /> {locating ? 'Locating…' : 'Get current'}</button>
            </div>
          </form>
        </DialogContent>
      </Dialog>
    </>
  )
}
