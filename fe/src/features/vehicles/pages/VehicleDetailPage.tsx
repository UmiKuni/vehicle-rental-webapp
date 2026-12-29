import { useCallback, useEffect, useRef, useState } from 'react'
import { useInfiniteQuery, useQuery } from '@tanstack/react-query'
import { useLocation, useNavigate, useParams } from 'react-router-dom'
import { ArrowLeft, CarFront, Fuel, Gauge, MapPin, Motorbike, ShieldCheck, Star, Users } from 'lucide-react'
import { useVehicleDetail } from '../hooks/useVehicles'
import { BookingModal } from '../components/BookingModal'
import { GoongVehicleMap } from '../components/GoongVehicleMap'
import { VehicleGallery } from '../components/VehicleGallery'
import { VehicleReviews } from '../components/VehicleReviews'
import { reviewApi } from '../api/review.api'
import {
  calculateDistanceKm,
  formatDistanceKm,
  readSavedSearchCoordinates,
  type Coordinates,
  type GpsCoordinates,
} from '../lib/location'
import { ErrorState } from '@/shared/components/common/StateViews'
import { CardSkeleton } from '@/shared/components/common/Skeleton'
import type { Vehicle } from '@/types/vehicle.types'
import { ROUTES } from '@/shared/constants'
import { useAuth } from '@/shared/contexts/AuthContext'

interface VehicleDetailLocationState {
  pickupAt?: string
  returnAt?: string
  resumeBookingVehicleId?: string
  userLocation?: Coordinates
  distanceKm?: number
}

const money = (amount: number) => new Intl.NumberFormat('en-US').format(amount)

export default function VehicleDetailPage() {
  const { user } = useAuth()
  const verificationRequired = user?.role === 'CUSTOMER' && user.isVerified !== true
  const { vehicleId } = useParams()
  const navigate = useNavigate()
  const location = useLocation()
  const { data: vehicle, isLoading, isError, refetch } = useVehicleDetail(vehicleId)
  const ratingSummary = useQuery({
    queryKey: ['vehicle-rating-summary', vehicleId],
    queryFn: () => reviewApi.getVehicleRatingSummary(vehicleId!),
    enabled: !!vehicleId,
  })
  const reviews = useInfiniteQuery({
    queryKey: ['vehicle-reviews', vehicleId],
    queryFn: ({ pageParam }) => reviewApi.getVehicleReviews(vehicleId!, pageParam),
    initialPageParam: 1,
    getNextPageParam: (lastPage) => lastPage.page < lastPage.totalPages ? lastPage.page + 1 : undefined,
    enabled: !!vehicleId,
  })
  const [bookingVehicle, setBookingVehicle] = useState<Vehicle | null>(null)
  const [descriptionExpanded, setDescriptionExpanded] = useState(false)
  const reviewsRef = useRef<HTMLDivElement>(null)
  const locationState = (location.state as VehicleDetailLocationState | null) ?? {}
  const [userLocation, setUserLocation] = useState<GpsCoordinates | undefined>(
    () => locationState.userLocation ?? readSavedSearchCoordinates(),
  )
  const [locating, setLocating] = useState(false)

  const locateUser = useCallback((): Promise<boolean> => new Promise((resolve) => {
    if (!navigator.geolocation) {
      resolve(false)
      return
    }
    setLocating(true)
    navigator.geolocation.getCurrentPosition(
      ({ coords }) => {
        setUserLocation({
          latitude: coords.latitude,
          longitude: coords.longitude,
          accuracyMeters: coords.accuracy,
        })
        setLocating(false)
        resolve(true)
      },
      () => {
        setLocating(false)
        resolve(false)
      },
      { enableHighAccuracy: false, timeout: 8000, maximumAge: 300000 },
    )
  }), [])

  useEffect(() => {
    const frame = window.requestAnimationFrame(() => {
      setDescriptionExpanded(false)
      setBookingVehicle(null)
    })
    return () => window.cancelAnimationFrame(frame)
  }, [vehicleId])

  useEffect(() => {
    if (!vehicle || locationState.resumeBookingVehicleId !== vehicle.id) return
    const frame = window.requestAnimationFrame(() => {
      setBookingVehicle(vehicle)
      navigate(`${location.pathname}${location.search}`, {
        replace: true,
        state: { pickupAt: locationState.pickupAt, returnAt: locationState.returnAt },
      })
    })
    return () => window.cancelAnimationFrame(frame)
  }, [vehicle, locationState.resumeBookingVehicleId, locationState.pickupAt, locationState.returnAt, location.pathname, location.search, navigate])

  if (isLoading) return <div className="vehicle-detail-loading"><CardSkeleton /></div>
  if (isError || !vehicle) return <div className="vehicle-detail-loading"><ErrorState message="Could not load vehicle details." onRetry={() => void refetch()} /></div>

  const description = vehicle.description?.trim() ?? ''
  const shouldTruncateDescription = description.length > 190
  const visibleDescription = shouldTruncateDescription && !descriptionExpanded ? `${description.slice(0, 190).trimEnd()}…` : description
  const averageRating = ratingSummary.data?.averageRating ?? vehicle.rating
  const reviewCount = ratingSummary.data?.totalReviews ?? vehicle.reviewCount ?? vehicle.reviews?.length ?? 0
  const provider = vehicle.provider
  const TypeIcon = vehicle.vehicleType === 'Motorbike' ? Motorbike : CarFront
  const hasVehicleCoordinates = vehicle.latitude != null && vehicle.longitude != null
  const distanceKm = userLocation && hasVehicleCoordinates
    ? calculateDistanceKm(userLocation, { latitude: vehicle.latitude!, longitude: vehicle.longitude! })
    : locationState.distanceKm
  const distanceLabel = formatDistanceKm(distanceKm)

  const goBack = () => {
    if (location.key !== 'default') navigate(-1)
    else navigate(ROUTES.SEARCH)
  }

  return (
    <div className="vehicle-detail-page">
      <header className="detail-topbar">
        <button type="button" onClick={goBack} aria-label="Go back"><ArrowLeft size={19} /></button>
        <h1>Vehicle Details</h1>
      </header>

      <VehicleGallery key={vehicle.id} vehicle={vehicle} />

      <main className="detail-main">
        <section className="vehicle-overview">
          <div className="detail-eyebrow inline-flex items-center gap-1.5"><TypeIcon size={14} aria-hidden="true" />{vehicle.vehicleType} · {vehicle.brand}{vehicle.modelYear ? ` · ${vehicle.modelYear}` : ''}</div>
          <div className="detail-title-row">
            <h2>{vehicle.name}</h2>
            <button type="button" className="detail-rating" onClick={() => reviewsRef.current?.scrollIntoView({ behavior: 'smooth', block: 'start' })} aria-label={`View ${reviewCount} reviews`}>
              <Star size={15} fill="currentColor" /> {averageRating > 0 ? averageRating.toFixed(1) : '—'} <small>({reviewCount})</small>
            </button>
          </div>
          <p className="detail-location">
            <MapPin size={16} />
            <span>{vehicle.location}</span>
            {distanceLabel && <span className="detail-distance-badge">· {distanceLabel} away</span>}
          </p>
          <p className={`vehicle-description ${shouldTruncateDescription && !descriptionExpanded ? 'is-clamped' : ''}`}>
            {visibleDescription || 'The owner has not provided a description for this vehicle.'}
          </p>
          {shouldTruncateDescription && <button type="button" className="vehicle-description-toggle" onClick={() => setDescriptionExpanded((expanded) => !expanded)}>{descriptionExpanded ? 'Show less' : 'Show more'}</button>}
        </section>

        <section className="detail-specs" aria-label="Technical specifications">
          <div><Users size={18} /><span>{vehicle.seats} seats</span></div>
          <div><Gauge size={18} /><span>{vehicle.transmission === 'AUTOMATIC' ? 'Automatic' : 'Manual'}</span></div>
          {vehicle.fuelType && <div><Fuel size={18} /><span>{vehicle.fuelType}</span></div>}
        </section>

        {hasVehicleCoordinates && (
          <section className="detail-section detail-map-section">
            <h2>Pickup Location</h2>
            <div className="detail-map-stage">
              <GoongVehicleMap
                vehicles={[vehicle]}
                selectedVehicleId={vehicle.id}
                userLocation={userLocation}
                locating={locating}
                onLocate={locateUser}
                compact
              />
            </div>
          </section>
        )}

        <section className="detail-section">
          <h2>Features</h2>
          {(vehicle.features?.length ?? 0) > 0 ? <div className="detail-features">{vehicle.features?.map((feature) => <span key={feature}><ShieldCheck size={14} />{feature}</span>)}</div> : <p className="detail-muted">Feature information is not included in the current vehicle API.</p>}
        </section>

        <section className="detail-section provider-section">
          <h2>Provider</h2>
          {provider ? (
            <div className="vehicle-provider-card">
              {provider.avatarUrl ? <img src={provider.avatarUrl} alt="" /> : <span className="vehicle-provider-avatar">{provider.name.slice(0, 1).toUpperCase()}</span>}
              <div><strong>{provider.name}</strong>{provider.description && <p>{provider.description}</p>}</div>
              {provider.rating !== undefined && <span className="vehicle-provider-rating"><Star size={13} fill="currentColor" /> {provider.rating.toFixed(1)}{provider.reviewCount !== undefined && ` (${provider.reviewCount})`}</span>}
            </div>
          ) : <p className="detail-muted">Provider information is not available.</p>}
        </section>

        <section className="detail-section detail-price-section">
          <h2>Rental Price &amp; Fees</h2>
          <div className="detail-cost-row"><span>Starting rental price</span><strong>{money(vehicle.pricePerDay)} VND <small>/ day</small></strong></div>
          <div className="detail-cost-row"><span>Security deposit</span><strong>{money(vehicle.depositAmount)} VND</strong></div>
          {(vehicle.additionalFees ?? []).map((fee, index) => <div className="detail-cost-row" key={`${fee.name}-${index}`}><span>{fee.name}{fee.description && <small className="detail-fee-description">{fee.description}</small>}</span><strong>{money(fee.amount)} VND</strong></div>)}
        </section>

        <section className="detail-rating-summary">
          <div><span className="detail-rating-large"><Star size={21} fill="currentColor" /> {averageRating > 0 ? averageRating.toFixed(1) : '—'}</span><p>{reviewCount} reviews</p></div>
          <button type="button" onClick={() => reviewsRef.current?.scrollIntoView({ behavior: 'smooth', block: 'start' })}>View reviews</button>
        </section>

        <div ref={reviewsRef}>
          <VehicleReviews
            key={vehicle.id}
            reviews={reviews.data?.pages.flatMap((page) => page.items) ?? []}
            totalCount={reviews.data?.pages[0]?.totalCount ?? reviewCount}
            hasMore={reviews.hasNextPage}
            isLoadingMore={reviews.isFetchingNextPage}
            isLoading={reviews.isPending}
            isError={reviews.isError}
            onLoadMore={() => void reviews.fetchNextPage()}
          />
        </div>
      </main>

      <div className="vehicle-booking-bar">
        <div><span>Rental price</span><strong>{money(vehicle.pricePerDay)} <small>VND / day</small></strong></div>
        <button type="button" onClick={() => setBookingVehicle(vehicle)} disabled={!vehicle.isAvailable || verificationRequired} title={verificationRequired ? 'Verify your account in Profile before booking.' : undefined}>Book Now</button>
      </div>
      <BookingModal
        key={bookingVehicle ? `${bookingVehicle.id}-${locationState.pickupAt ?? ''}-${locationState.returnAt ?? ''}` : 'closed'}
        vehicle={bookingVehicle}
        onClose={() => setBookingVehicle(null)}
        onSuccess={(booking) => navigate(`/booking/${booking.id}`)}
        initialStartDate={locationState.pickupAt}
        initialEndDate={locationState.returnAt}
      />
    </div>
  )
}
