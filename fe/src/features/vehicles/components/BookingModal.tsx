import { useEffect, useState } from 'react'
import { useQuery } from '@tanstack/react-query'
import apiClient from '@/shared/lib/axios'
import { getApiErrorCode, resolveApiErrorMessage } from '@/shared/lib/error-messages'
import { CarFront, LogIn, Motorbike, ShieldAlert } from 'lucide-react'
import { Link, useLocation, useNavigate } from 'react-router-dom'
import type { Vehicle, VehicleType } from '@/types/vehicle.types'
import type { Booking, RentalPurpose } from '@/types/booking.types'
import { useCreateBooking } from '@/features/bookings/hooks/useBookings'
import { useAuth } from '@/shared/contexts/AuthContext'
import { availabilityApi, pricingApi } from '@/features/vehicles/api/vehicle.api'
import { ROUTES } from '@/shared/constants'
import { Button } from '@/shared/components/ui/Button'
import { Dialog, DialogContent, DialogDescription, DialogTitle } from '@/shared/components/ui/Dialog'
import { BookingPriceSummary } from './BookingPriceSummary'
import { BookingDatesDelivery } from './BookingDatesDelivery'
import { BookingScheduleCalendar } from './BookingScheduleCalendar'

const compatibleLicenseClasses: Record<VehicleType, ReadonlySet<string>> = {
  Car: new Set(['B1', 'B2', 'B', 'C', 'D1', 'D2', 'D', 'E', 'FC', 'IDP']),
  Motorbike: new Set(['A1', 'A2', 'A', 'IDP']),
}

const licenseRequirement: Record<VehicleType, string> = {
  Car: 'A verified car license (B1, B2, B, C, D1, D2, D, E, FC) or IDP is required.',
  Motorbike: 'A verified motorbike license (A1, A2, A) or IDP is required.',
}

const HOUR_MS = 3_600_000
const MAX_RENTAL_HOURS = 365 * 24

function toVietnamDateTimeInput(date: Date) {
  return new Date(date.getTime() + 7 * HOUR_MS).toISOString().slice(0, 16)
}

function fromVietnamDateTimeInput(value: string) {
  if (!/^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}$/.test(value)) return null
  const date = new Date(`${value}:00+07:00`)
  return Number.isNaN(date.getTime()) || toVietnamDateTimeInput(date) !== value ? null : date
}

function initialPickupTime(value: string | undefined, earliest: Date, latest: Date) {
  let requested: Date | null = null
  const dateOnly = !!value && /^\d{4}-\d{2}-\d{2}$/.test(value)
  if (value) {
    if (dateOnly) requested = fromVietnamDateTimeInput(`${value}T10:00`)
    else if (/^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}$/.test(value)) requested = fromVietnamDateTimeInput(value)
    else {
      const parsed = new Date(value)
      if (!Number.isNaN(parsed.getTime())) requested = parsed
    }
  }
  const comfortableStart = new Date(earliest.getTime() + 30 * 60_000)
  const safeStart = requested && requested >= (dateOnly ? comfortableStart : earliest) && requested <= latest ? requested : comfortableStart
  return toVietnamDateTimeInput(safeStart)
}

interface BookingModalProps {
  vehicle: Vehicle | null
  onClose: () => void
  onSuccess: (booking: Booking) => void
  initialStartDate?: string
  initialEndDate?: string
}

export function BookingModal({ vehicle, onClose, onSuccess, initialStartDate, initialEndDate }: BookingModalProps) {
  const { user } = useAuth()
  const isOwnerAccount = user?.role === 'OWNER'
  const navigate = useNavigate()
  const location = useLocation()
  const { mutate: createBooking, isPending } = useCreateBooking()

  const [now, setNow] = useState(() => Date.now())
  useEffect(() => {
    const timer = window.setInterval(() => setNow(Date.now()), 60_000)
    return () => window.clearInterval(timer)
  }, [])
  const earliestPickup = new Date(Math.ceil((now + 15 * HOUR_MS + 60_000) / 60_000) * 60_000)
  const latestPickup = new Date(Math.floor((now + 30 * 24 * HOUR_MS) / 60_000) * 60_000)
  const minStartDateTime = toVietnamDateTimeInput(earliestPickup)
  const maxStartDateTime = toVietnamDateTimeInput(latestPickup)
  const [startDateTime, setStartDateTime] = useState(() => initialPickupTime(initialStartDate, earliestPickup, latestPickup))
  const [rentalHours, setRentalHours] = useState(() => {
    if (!initialEndDate?.includes('T') || !initialStartDate?.includes('T')) return 4
    const start = new Date(initialStartDate)
    const end = new Date(initialEndDate)
    const hours = (end.getTime() - start.getTime()) / HOUR_MS
    return Number.isInteger(hours) && hours >= 4 && hours <= MAX_RENTAL_HOURS ? hours : 4
  })
  const [rentalDays, setRentalDays] = useState(() => {
    if (!initialEndDate?.includes('T') || !initialStartDate?.includes('T')) return 1
    const hours = (new Date(initialEndDate).getTime() - new Date(initialStartDate).getTime()) / HOUR_MS
    return Number.isFinite(hours) && hours > 0 ? Math.min(365, Math.ceil(hours / 24)) : 1
  })
  const pricingPlan = useQuery({
    queryKey: ['vehicle-pricing-plan', vehicle?.id],
    queryFn: () => pricingApi.getPlan(vehicle!.id),
    enabled: !!vehicle,
    staleTime: 60_000,
  })
  const durationUnit: 'hours' | 'days' | null = pricingPlan.isSuccess
    ? (pricingPlan.data.hourlyRate?.amount ?? 0) > 0 ? 'hours' : 'days'
    : null
  const rentalDuration = durationUnit === 'days' ? rentalDays : rentalHours
  const durationHours = durationUnit === 'days' ? rentalDays * 24 : rentalHours
  const pickupLocation = vehicle?.location?.trim() ?? ''
  const [purpose, setPurpose] = useState<RentalPurpose>('Personal')
  const [purposeNote, setPurposeNote] = useState('')
  const [bookingLicenseError, setBookingLicenseError] = useState(false)
  const [calendarOpen, setCalendarOpen] = useState(false)
  const startTime = fromVietnamDateTimeInput(startDateTime)
  const endTime = startTime && durationUnit ? new Date(startTime.getTime() + durationHours * HOUR_MS) : null
  const startIso = startTime?.toISOString() ?? ''
  const endIso = endTime?.toISOString() ?? ''
  const validDates = !!startTime && startTime >= earliestPickup && startTime <= latestPickup && !!durationUnit && Number.isInteger(rentalDuration) && rentalDuration >= (durationUnit === 'days' ? 1 : 4) && rentalDuration <= (durationUnit === 'days' ? 365 : MAX_RENTAL_HOURS)
  const availability = useQuery({
    queryKey: ['vehicle-availability', vehicle?.id, startIso, endIso],
    queryFn: () => availabilityApi.check(vehicle!.id, startIso, endIso),
    enabled: !!vehicle && validDates && !isOwnerAccount,
    staleTime: 30_000,
  })
  const quote = useQuery({
    queryKey: ['vehicle-pricing-quote', vehicle?.id, startIso, endIso],
    queryFn: () => pricingApi.quote(vehicle!.id, startIso, endIso),
    enabled: !!vehicle && validDates,
    staleTime: 30_000,
  })
  const quoteErrorMessage = quote.error
    ? resolveApiErrorMessage(quote.error, 'Could not calculate the rental quote.')
    : 'Could not calculate the rental quote.'
  const eligibility = useQuery({
    queryKey: ['booking-eligibility', user?.id],
    queryFn: async () => (await apiClient.get<{ isEligible: boolean; ineligibilityReason?: string | null; verifiedLicenseClasses?: string[] | null }>(`/users/eligibility/${user!.id}`)).data,
    enabled: !!user && !!vehicle && !isOwnerAccount,
    staleTime: 0,
  })
  const contact = useQuery({
    queryKey: ['user-contact', user?.id],
    queryFn: async () => (await apiClient.get<{ fullName: string; phone: string }>(`/users/contact/${user!.id}`)).data,
    enabled: !!user && !!vehicle && !isOwnerAccount,
    staleTime: 5 * 60 * 1000,
  })

  if (!vehicle) return null

  const eligibilityReason = eligibility.data?.ineligibilityReason ?? ''
  const needsVerification = /CCCD|GPLX|license/i.test(eligibilityReason)
  const verifiedClasses = eligibility.data?.verifiedLicenseClasses
  const incompatibleLicense = eligibility.data?.isEligible === true && Array.isArray(verifiedClasses)
    && !verifiedClasses.some((licenseClass) => compatibleLicenseClasses[vehicle.vehicleType].has(licenseClass))
  const TypeIcon = vehicle.vehicleType === 'Motorbike' ? Motorbike : CarFront
  const rentalAmount = quote.data?.total.amount ?? null
  const depositAmount = quote.data?.depositAmount.amount ?? vehicle.depositAmount
  const totalAmount = rentalAmount === null ? null : rentalAmount + depositAmount
  const returnDateTime = endTime
    ? new Intl.DateTimeFormat('en-GB', { timeZone: 'Asia/Ho_Chi_Minh', day: 'numeric', month: 'short', year: 'numeric', hour: '2-digit', minute: '2-digit', hour12: false }).format(endTime)
    : 'Select pick-up time'

  const selectScheduledDate = (day: string) => {
    const time = /^\d{2}:\d{2}$/.test(startDateTime.slice(11, 16)) ? startDateTime.slice(11, 16) : '10:00'
    const candidate = `${day}T${time}`
    setStartDateTime(candidate < minStartDateTime ? minStartDateTime : candidate > maxStartDateTime ? maxStartDateTime : candidate)
  }

  const requestLogin = () => {
    const previousState = location.state && typeof location.state === 'object' ? location.state : {}
    navigate(ROUTES.PROFILE_AUTH, {
      state: {
        from: {
          pathname: location.pathname,
          search: location.search,
          state: { ...previousState, pickupAt: startIso, returnAt: endIso, resumeBookingVehicleId: vehicle.id, resumeBookingVehicle: vehicle },
        },
      },
      replace: true,
    })
  }

  const handleSubmit = (e: React.FormEvent) => {
    e.preventDefault()
    if (!user) {
      requestLogin()
      return
    }
    if (isOwnerAccount) return
    if (!validDates || !pickupLocation || (purpose === 'Other' && !purposeNote.trim()) || eligibility.isLoading || eligibility.isError || !eligibility.data?.isEligible || incompatibleLicense || availability.isLoading || availability.isError || !availability.data?.isAvailable || quote.isLoading || quote.isError || !quote.data) return

    setBookingLicenseError(false)
    createBooking(
      {
        vehicleId: vehicle.id,
        startDate: startIso,
        endDate: endIso,
        pickupLocation,
        purpose,
        purposeNote: purpose === 'Other' ? purposeNote.trim() : undefined,
      },
      {
        onSuccess: (booking) => {
          onSuccess(booking)
          onClose()
        },
        onError: (error) => {
          if (getApiErrorCode(error) === 'booking.incompatible_driver_license') {
            setBookingLicenseError(true)
          }
        },
      }
    )
  }

  return (
    <Dialog open onOpenChange={(open) => { if (!open) onClose() }}>
      <DialogContent className="booking-modal-panel bottom-0 left-0 top-auto flex max-h-[88dvh] w-full max-w-none translate-x-0 translate-y-0 flex-col overflow-hidden rounded-b-none rounded-t-2xl border-border bg-background p-0 shadow-2xl sm:bottom-auto sm:left-1/2 sm:top-1/2 sm:max-w-lg sm:-translate-x-1/2 sm:-translate-y-1/2 sm:rounded-2xl">
        {/* Sticky Header */}
        <div className="flex items-center justify-between border-b border-border bg-background px-5 pb-3 pt-4 pr-14 shrink-0">
          <div className="flex items-center gap-3 min-w-0">
            {vehicle.imageUrl
              ? <img src={vehicle.imageUrl} alt={vehicle.name} className="h-11 w-16 rounded-xl object-cover border border-border shrink-0" />
              : <span className="grid h-11 w-16 shrink-0 place-items-center rounded-xl border border-border bg-muted text-muted-foreground"><TypeIcon size={24} aria-hidden="true" /></span>}
            <div className="min-w-0">
              <DialogTitle className="truncate text-sm font-bold leading-5 text-foreground sm:text-base">Book {vehicle.name}</DialogTitle>
              <DialogDescription className="sr-only">Choose a pickup time and rental duration, then review the station and price before booking.</DialogDescription>
              <p className="text-xs font-bold text-[#1a8a9d]">
                {new Intl.NumberFormat('en-US').format(vehicle.pricePerDay)} VND / day
              </p>
            </div>
          </div>
        </div>

        {/* Scrollable Form Body */}
        <form id="booking-form" onSubmit={handleSubmit} className="booking-modal-form overflow-y-auto flex-1 px-5 py-4 space-y-4 text-xs">
          {/* Guest notice */}
          {!user && (
            <div className="rounded-2xl border border-cyan-500/30 bg-cyan-500/10 p-3 text-xs flex items-start gap-2.5">
              <LogIn className="size-4 text-[#1a8a9d] shrink-0 mt-0.5" />
              <div className="flex-1 min-w-0">
                <span className="font-bold text-foreground">You are browsing as a Guest</span>
                <p className="text-[11px] text-muted-foreground mt-0.5 leading-relaxed">
                  Sign in to reserve this {vehicle.vehicleType.toLowerCase()}.
                </p>
              </div>
            </div>
          )}

          {user && !isOwnerAccount && eligibility.isPending && <p className="text-xs text-muted-foreground">Checking booking eligibility…</p>}
          {!isOwnerAccount && <p className="flex items-start gap-2 text-[11px] leading-5 text-muted-foreground"><ShieldAlert size={14} className="mt-0.5 shrink-0" aria-hidden="true" />{licenseRequirement[vehicle.vehicleType]}</p>}
          {isOwnerAccount && <div className="rounded-xl border border-[#b8d8cb] bg-[#edf7f2] p-3 text-xs leading-5 text-[#315c4e]">This account uses the owner workspace. Customer booking is kept in the customer account flow. <Link to={ROUTES.OWNER_DASHBOARD} className="font-bold underline">Open owner workspace</Link></div>}
          {user && eligibility.isError && <div role="alert" className="rounded-xl bg-destructive/10 p-3 text-xs text-destructive">Could not check booking eligibility. <button type="button" className="underline" onClick={() => void eligibility.refetch()}>Retry</button></div>}
          {user && eligibility.data && !eligibility.data.isEligible && (
            <div className="rounded-2xl border border-amber-300/60 bg-amber-500/10 p-3 text-xs flex items-start gap-2.5">
              <ShieldAlert className="size-4 text-amber-500 shrink-0 mt-0.5" />
              <div className="flex-1 min-w-0">
                <span className="font-bold text-amber-700 dark:text-amber-400">Booking requirements not met</span>
                <p className="text-[11px] text-muted-foreground mt-0.5 leading-relaxed">
                  {eligibilityReason || 'This account is not currently eligible to book.'}
                </p>
                <Link to={needsVerification ? ROUTES.PROFILE_VERIFY : ROUTES.PROFILE_EDIT} className="mt-1 inline-block text-[11px] font-bold text-[#1a8a9d] hover:underline">
                  Resolve account requirement →
                </Link>
              </div>
            </div>
          )}
          {user && incompatibleLicense && <div role="alert" className="rounded-xl border border-amber-300/60 bg-amber-500/10 p-3 text-xs leading-5"><strong className="text-amber-800">Your verified license does not cover this {vehicle.vehicleType.toLowerCase()}.</strong><p className="m-0 mt-1 text-muted-foreground">Verified classes: {verifiedClasses?.join(', ') || 'none'}.</p><Link to={ROUTES.PROFILE_VERIFY} className="mt-1 inline-block font-bold text-[#1a8a9d] underline">Add a compatible license</Link></div>}
          {user && bookingLicenseError && !incompatibleLicense && <div role="alert" className="rounded-xl border border-amber-300/60 bg-amber-500/10 p-3 text-xs leading-5"><strong className="text-amber-800">The backend requires a compatible verified license for this {vehicle.vehicleType.toLowerCase()}.</strong><Link to={ROUTES.PROFILE_VERIFY} className="mt-1 block font-bold text-[#1a8a9d] underline">Review your license verification</Link></div>}

          {/* Dates & Delivery */}
          <BookingDatesDelivery
            startDateTime={startDateTime}
            minStartDateTime={minStartDateTime}
            maxStartDateTime={maxStartDateTime}
            durationUnit={durationUnit}
            rentalOptionsError={pricingPlan.isError}
            rentalDuration={rentalDuration}
            minDuration={durationUnit === 'days' ? 1 : 4}
            maxDuration={durationUnit === 'days' ? 365 : MAX_RENTAL_HOURS}
            onStartDateTimeChange={setStartDateTime}
            onRentalDurationChange={durationUnit === 'days' ? setRentalDays : setRentalHours}
            onSeeCalendar={() => setCalendarOpen(true)}
            availabilityFeedback={<>
              {validDates && availability.isLoading && <p role="status" className="text-xs text-muted-foreground">Checking vehicle availability…</p>}
              {validDates && availability.data?.isAvailable === true && <p role="status" className="text-xs font-medium text-emerald-700 dark:text-emerald-400">Available for the selected rental period.</p>}
              {validDates && availability.data?.isAvailable === false && <p role="alert" className="text-xs font-medium text-destructive">{availability.data.conflictReason || 'This vehicle is not available for the selected dates.'}</p>}
              {validDates && availability.isError && <p role="alert" className="text-xs font-medium text-destructive">Could not check availability. <button type="button" className="underline" onClick={() => void availability.refetch()}>Try again</button></p>}
            </>}
          />
          {pricingPlan.isError && <p role="alert" className="text-xs font-medium text-destructive">Could not load this vehicle’s rental options. <button type="button" className="underline" onClick={() => void pricingPlan.refetch()}>Try again</button></p>}

          <div className="space-y-2">
            <div className="flex items-center justify-between gap-3">
              <label htmlFor="booking-purpose" className="text-xs font-semibold text-foreground">Purpose</label>
              <select id="booking-purpose" value={purpose} onChange={(event) => setPurpose(event.target.value as RentalPurpose)} className="h-11 w-[154px] shrink-0 rounded-xl border border-border bg-background px-2 text-xs text-foreground">
                <option value="Personal">Personal</option><option value="Business">Business</option><option value="FamilyTrip">Family trip</option><option value="AirportTransfer">Airport transfer</option><option value="Event">Event</option><option value="Other">Other</option>
              </select>
            </div>
            {purpose === 'Other' && <div><label htmlFor="booking-purpose-note" className="mb-1 block text-xs text-muted-foreground">Tell us the purpose</label><textarea id="booking-purpose-note" value={purposeNote} onChange={(event) => setPurposeNote(event.target.value.slice(0, 500))} maxLength={500} required rows={2} className="w-full rounded-xl border border-border bg-background p-3 text-sm text-foreground" placeholder="Reason for this rental"/><p className="mt-1 text-right text-[10px] text-muted-foreground">{purposeNote.length}/500</p></div>}
          </div>

          <section aria-labelledby="booking-summary-heading" className="rounded-2xl border border-border bg-muted/30 p-3">
            <h3 id="booking-summary-heading" className="mb-2 text-xs font-bold text-foreground">Summary</h3>
            <dl className="divide-y divide-border/60 text-xs">
              <div className="flex justify-between gap-3 py-2">
                <dt className="shrink-0 text-muted-foreground">Personal contact</dt>
                <dd className="min-w-0 text-right font-medium text-foreground">
                  {user ? <>{contact.data?.fullName || user.fullName}{contact.isLoading ? ' · Loading phone…' : contact.data?.phone ? ` · ${contact.data.phone}` : ''}</> : 'Sign in to add contact'}
                  {contact.isError && <span className="block text-destructive">Could not load contact.</span>}
                </dd>
              </div>
              <div className="flex justify-between gap-3 py-2">
                <dt className="shrink-0 text-muted-foreground">Pickup location</dt>
                <dd className="min-w-0 text-right font-medium text-foreground">{pickupLocation || 'Station address unavailable'}</dd>
              </div>
              <div className="flex justify-between gap-3 py-2">
                <dt className="shrink-0 text-muted-foreground">Return date time</dt>
                <dd className="text-right font-medium text-foreground" aria-live="polite">{returnDateTime}</dd>
              </div>
            </dl>
          </section>

          {/* Pricing Breakdown */}
          <BookingPriceSummary
            rentalDuration={rentalDuration}
            durationUnit={durationUnit}
            rentalAmount={rentalAmount}
            depositAmount={depositAmount}
            totalAmount={totalAmount}
          />
          {validDates && quote.isLoading && <p className="text-xs text-muted-foreground">Calculating rental quote…</p>}
          {quote.isError && <p role="alert" className="text-xs font-medium text-destructive">{quoteErrorMessage} <button type="button" className="underline" onClick={() => void quote.refetch()}>Try again</button></p>}
          {!startTime && <p role="alert" className="text-xs font-medium text-destructive">Choose a valid pick-up date and time.</p>}
          {startTime && startTime < earliestPickup && <p role="alert" className="text-xs font-medium text-destructive">Pick-up must be at least 15 hours from now.</p>}
          {startTime && startTime > latestPickup && <p role="alert" className="text-xs font-medium text-destructive">Pick-up must be within 30 days from now.</p>}
          {!pickupLocation && <p role="alert" className="text-xs font-medium text-destructive">This vehicle has no station address. Booking is unavailable until the owner adds one.</p>}
        </form>

        {/* Sticky Action Footer */}
        <div className="px-5 py-3 border-t border-border bg-background/95 backdrop-blur-sm shrink-0 safe-area-pb">
          {user ? (
            <Button
              form="booking-form"
              type="submit"
              loading={isPending}
              disabled={isOwnerAccount || !validDates || !pickupLocation || (purpose === 'Other' && !purposeNote.trim()) || eligibility.isLoading || eligibility.isError || !eligibility.data?.isEligible || incompatibleLicense || availability.isLoading || availability.isError || !availability.data?.isAvailable || quote.isLoading || quote.isError || !quote.data}
              className="w-full h-12 rounded-xl bg-[#1a8a9d] hover:bg-[#147485] text-white font-bold text-sm shadow-md transition-all active-press"
            >
              {totalAmount === null ? 'Calculating price…' : `Confirm Booking · ${new Intl.NumberFormat('en-US').format(totalAmount)} VND`}
            </Button>
          ) : (
            <Button
              type="button"
              onClick={requestLogin}
              disabled={!pickupLocation || !validDates}
              className="w-full h-12 rounded-xl bg-[#1a8a9d] hover:bg-[#147485] text-white font-bold text-sm shadow-md transition-all active-press flex items-center justify-center gap-2"
            >
              <LogIn className="size-4" />
              <span>{totalAmount === null ? 'Sign in to book' : `Sign in to book · ${new Intl.NumberFormat('en-US').format(totalAmount)} VND`}</span>
            </Button>
          )}
        </div>
        {calendarOpen && <BookingScheduleCalendar
          vehicleId={vehicle.id}
          startDateTime={startDateTime}
          minStartDateTime={minStartDateTime}
          maxStartDateTime={maxStartDateTime}
          onSelectDate={selectScheduledDate}
          onClose={() => setCalendarOpen(false)}
        />}
      </DialogContent>
    </Dialog>
  )
}
