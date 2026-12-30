import { useCallback, useEffect, useMemo, useRef, useState } from 'react'
import { useLocation as useRouterLocation, useNavigate } from 'react-router-dom'
import type { Vehicle, VehicleFilterParams } from '@/types/vehicle.types'
import { useVehicles } from '../hooks/useVehicles'
import { VehicleFilterBar } from '../components/VehicleFilterBar'
import { GoongVehicleMap } from '../components/GoongVehicleMap'
import { SearchResultsSheet } from '../components/SearchResultsSheet'
import { BookingModal } from '../components/BookingModal'
import { reverseGeocode } from '../lib/reverseGeocode'
import { calculateDistanceKm, type Coordinates, type GpsCoordinates } from '../lib/location'
import { useDebounce } from '@/shared/hooks/useDebounce'

const LOCATION_UPDATE_THRESHOLD_KM = 0.15

function localDateInputValue(date = new Date()) {
  return `${date.getFullYear()}-${String(date.getMonth() + 1).padStart(2, '0')}-${String(date.getDate()).padStart(2, '0')}`
}

function nextDateInputValue(value: string) {
  const date = new Date(`${value}T12:00:00`)
  date.setDate(date.getDate() + 1)
  return localDateInputValue(date)
}

function addDaysToDateInput(value: string, days: number) {
  const date = new Date(`${value}T12:00:00`)
  date.setDate(date.getDate() + days)
  return localDateInputValue(date)
}

export default function SearchVehiclesPage() {
  const navigate = useNavigate()
  const routerLocation = useRouterLocation()
  const today = localDateInputValue()
  const maxBookingDate = addDaysToDateInput(today, 30)
  const [hasSavedFilters] = useState(() => {
    try { return Boolean(sessionStorage.getItem('vehicle-search-filters')) } catch { return false }
  })
  const [filters, setFilters] = useState<VehicleFilterParams>(() => {
    try {
      const saved = sessionStorage.getItem('vehicle-search-filters')
      if (!saved) return { category: 'ALL', vehicleType: 'ALL', transmission: 'ALL', radiusKm: 25, pickupAt: today }
      const parsed = JSON.parse(saved) as VehicleFilterParams
      const savedPickup = parsed.pickupAt?.slice(0, 10)
      return {
        category: 'ALL',
        transmission: 'ALL',
        ...parsed,
        vehicleType: parsed.vehicleType === 'Car' || parsed.vehicleType === 'Motorbike' ? parsed.vehicleType : 'ALL',
        radiusKm: Number.isInteger(parsed.radiusKm) && parsed.radiusKm! >= 0 && parsed.radiusKm! <= 50 ? parsed.radiusKm : 25,
        pickupAt: savedPickup && savedPickup >= today && savedPickup <= maxBookingDate ? savedPickup : today,
        returnAt: parsed.returnAt?.slice(0, 10),
      }
    } catch {
      return { category: 'ALL', vehicleType: 'ALL', transmission: 'ALL', radiusKm: 25, pickupAt: localDateInputValue() }
    }
  })
  const [location, setLocation] = useState(() => {
    try { return filters.latitude != null && filters.longitude != null ? sessionStorage.getItem('vehicle-search-location') ?? 'Near your current location' : 'All available locations' } catch { return 'All available locations' }
  })
  const [locating, setLocating] = useState(false)
  const [gpsLocation, setGpsLocation] = useState<GpsCoordinates | undefined>(undefined)
  const [cameraRequest, setCameraRequest] = useState<Coordinates>()
  const locationRequestId = useRef(0)
  const initialLocationRequested = useRef(false)
  const locationModeRef = useRef<'gps' | 'manual'>('gps')
  const watchIdRef = useRef<number | null>(null)
  const lastSearchCoordsRef = useRef<Coordinates | undefined>(
    filters.latitude != null && filters.longitude != null
      ? { latitude: filters.latitude, longitude: filters.longitude }
      : undefined,
  )
  const [isExpanded, setIsExpanded] = useState(false)
  const [selectedId, setSelectedId] = useState<string | null>(null)
  const [selectedVehicleForBooking, setSelectedVehicleForBooking] = useState<Vehicle | null>(null)
  const [resumedBookingTimes, setResumedBookingTimes] = useState<{ startAt: string; endAt: string } | null>(null)
  const debouncedSearch = useDebounce(filters.search, 300)
  const queryFilters = { ...filters, pickupAt: undefined, returnAt: undefined, search: debouncedSearch }
  const { data: vehicles = [], isLoading, isError, refetch } = useVehicles(queryFilters)

  const sortedVehicles = useMemo(() => vehicles, [vehicles])
  const selectedVehicle = sortedVehicles.find((vehicle) => vehicle.id === selectedId) ?? sortedVehicles[0]
  const currentMapLocation = useMemo(() => (
    filters.latitude != null && filters.longitude != null
      ? { latitude: filters.latitude, longitude: filters.longitude }
      : undefined
  ), [filters.latitude, filters.longitude])

  const startWatchingLocation = useCallback(() => {
    if (!navigator.geolocation || watchIdRef.current !== null) return
    watchIdRef.current = navigator.geolocation.watchPosition(
      ({ coords }) => {
        const nextGps: GpsCoordinates = {
          latitude: coords.latitude,
          longitude: coords.longitude,
          accuracyMeters: coords.accuracy,
        }
        setGpsLocation(nextGps)

        if (locationModeRef.current !== 'gps') return
        const last = lastSearchCoordsRef.current
        const movedEnough = !last || calculateDistanceKm(last, nextGps) >= LOCATION_UPDATE_THRESHOLD_KM
        if (!movedEnough) return

        const requestId = ++locationRequestId.current
        lastSearchCoordsRef.current = { latitude: nextGps.latitude, longitude: nextGps.longitude }
        setFilters((current) => ({ ...current, location: undefined, latitude: nextGps.latitude, longitude: nextGps.longitude }))
        void reverseGeocode(nextGps.latitude, nextGps.longitude)
          .then((area) => { if (requestId === locationRequestId.current) setLocation(area) })
          .catch(() => undefined)
      },
      () => undefined,
      { enableHighAccuracy: true, maximumAge: 15000, timeout: 10000 },
    )
  }, [])

  const locate = useCallback((): Promise<boolean> => new Promise((resolve) => {
    const requestId = ++locationRequestId.current
    if (!navigator.geolocation) {
      resolve(false)
      return
    }
    locationModeRef.current = 'gps'
    setLocating(true)
    navigator.geolocation.getCurrentPosition(
      ({ coords }) => {
        if (requestId !== locationRequestId.current) { resolve(false); return }
        const nextGps: GpsCoordinates = {
          latitude: coords.latitude,
          longitude: coords.longitude,
          accuracyMeters: coords.accuracy,
        }
        setGpsLocation(nextGps)
        lastSearchCoordsRef.current = { latitude: nextGps.latitude, longitude: nextGps.longitude }
        setCameraRequest({ latitude: nextGps.latitude, longitude: nextGps.longitude })
        setFilters((current) => ({ ...current, location: undefined, latitude: coords.latitude, longitude: coords.longitude }))
        setLocation('Near your current location')
        setLocating(false)
        startWatchingLocation()
        resolve(true)
        void reverseGeocode(coords.latitude, coords.longitude)
          .then((area) => { if (requestId === locationRequestId.current) setLocation(area) })
          .catch(() => undefined)
      },
      () => {
        if (requestId === locationRequestId.current) setLocating(false)
        resolve(false)
      },
      { enableHighAccuracy: false, timeout: 8000, maximumAge: 300000 }
    )
  }), [startWatchingLocation])

  const setManualLocation = useCallback((latitude: number, longitude: number) => {
    const requestId = ++locationRequestId.current
    locationModeRef.current = 'manual'
    setCameraRequest({ latitude, longitude })
    lastSearchCoordsRef.current = { latitude, longitude }
    setLocating(false)
    setFilters((current) => ({ ...current, location: undefined, latitude, longitude }))
    setLocation(`${latitude.toFixed(5)}, ${longitude.toFixed(5)}`)
    void reverseGeocode(latitude, longitude)
      .then((area) => { if (requestId === locationRequestId.current) setLocation(area) })
      .catch(() => undefined)
  }, [])

  useEffect(() => () => {
    if (watchIdRef.current !== null && navigator.geolocation) {
      navigator.geolocation.clearWatch(watchIdRef.current)
      watchIdRef.current = null
    }
  }, [])

  useEffect(() => {
    if (initialLocationRequested.current || (hasSavedFilters && location !== 'Finding your location...')) return
    const timer = window.setTimeout(() => {
      initialLocationRequested.current = true
      void locate()
    }, 0)
    return () => window.clearTimeout(timer)
  }, [hasSavedFilters, location, locate])
  useEffect(() => {
    try { sessionStorage.setItem('vehicle-search-filters', JSON.stringify(filters)) } catch { /* Search still works without storage access. */ }
  }, [filters])
  useEffect(() => {
    try { sessionStorage.setItem('vehicle-search-location', location) } catch { /* Search still works without storage access. */ }
  }, [location])
  useEffect(() => {
    const state = routerLocation.state as { resumeBookingVehicleId?: string; resumeBookingVehicle?: Vehicle; pickupAt?: string; returnAt?: string } | null
    if (routerLocation.pathname !== '/search' || !state?.resumeBookingVehicleId) return
    const requestedPickup = state.pickupAt?.slice(0, 10)
    const pickupAt = requestedPickup && requestedPickup >= today && requestedPickup <= maxBookingDate
      ? requestedPickup
      : today
    const requestedReturn = state.returnAt?.slice(0, 10)
    const returnAt = requestedReturn && requestedReturn > pickupAt
      ? requestedReturn
      : nextDateInputValue(pickupAt)
    const vehicle = sortedVehicles.find((item) => item.id === state.resumeBookingVehicleId)
      ?? (state.resumeBookingVehicle?.id === state.resumeBookingVehicleId ? state.resumeBookingVehicle : undefined)
    if (!vehicle) return
    const timer = window.setTimeout(() => {
      setSelectedVehicleForBooking(vehicle)
      setResumedBookingTimes(state.pickupAt && state.returnAt ? { startAt: state.pickupAt, endAt: state.returnAt } : null)
      setFilters((current) => ({ ...current, pickupAt, returnAt }))
      navigate(`${routerLocation.pathname}${routerLocation.search}`, {
        replace: true,
        state: { pickupAt, returnAt },
      })
    }, 0)
    return () => window.clearTimeout(timer)
  }, [sortedVehicles, routerLocation.state, routerLocation.pathname, routerLocation.search, navigate, today, maxBookingDate])

  return (
    <div className={`vehicle-search-page ${routerLocation.pathname === '/search' ? 'is-active' : ''} ${isExpanded ? 'is-expanded' : ''}`}>
      <VehicleFilterBar location={location} onLocate={locate} onManualLocation={setManualLocation} locating={locating} filters={filters} onApply={setFilters} />
      <div className="search-map-stage">
        <GoongVehicleMap
          vehicles={sortedVehicles}
          selectedVehicleId={selectedVehicle?.id}
          userLocation={gpsLocation}
          cameraRequest={cameraRequest}
          searchCenter={currentMapLocation}
          radiusKm={filters.radiusKm}
          locating={locating}
          onLocate={locate}
          onSelect={(vehicle) => {
            setSelectedId(vehicle.id)
            setIsExpanded(false)
          }}
        />
      </div>

      <SearchResultsSheet
        vehicles={sortedVehicles}
        vehicleType={filters.vehicleType}
        selectedVehicle={selectedVehicle}
        expanded={isExpanded}
        loading={isLoading}
        error={isError}
        onExpandedChange={setIsExpanded}
        onRetry={() => void refetch()}
        onClearFilters={() => setFilters((current) => ({ category: 'ALL', vehicleType: 'ALL', transmission: 'ALL', latitude: current.latitude, longitude: current.longitude, radiusKm: 25, pickupAt: current.pickupAt, returnAt: current.returnAt }))}
        onBook={(vehicle) => { setResumedBookingTimes(null); setSelectedVehicleForBooking(vehicle) }}
        onViewDetails={(car) => navigate(`/vehicles/${car.id}`, {
          state: {
            pickupAt: filters.pickupAt,
            returnAt: filters.returnAt,
            userLocation: gpsLocation ?? currentMapLocation,
            distanceKm: car.distanceKm,
          },
        })}
      />
      <BookingModal key={selectedVehicleForBooking ? `${selectedVehicleForBooking.id}-${resumedBookingTimes?.startAt ?? filters.pickupAt ?? ''}-${resumedBookingTimes?.endAt ?? filters.returnAt ?? ''}` : 'closed'} vehicle={routerLocation.pathname === '/search' ? selectedVehicleForBooking : null} onClose={() => { setSelectedVehicleForBooking(null); setResumedBookingTimes(null) }} onSuccess={(booking) => navigate(`/booking/${booking.id}`)} initialStartDate={resumedBookingTimes?.startAt ?? filters.pickupAt} initialEndDate={resumedBookingTimes?.endAt ?? filters.returnAt} />
    </div>
  )
}
