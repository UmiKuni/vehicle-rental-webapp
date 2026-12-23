import { useState } from 'react'
import { useQuery } from '@tanstack/react-query'
import { isAxiosError } from 'axios'
import apiClient from '@/shared/lib/axios'
import { CarFront, LogIn, Motorbike, ShieldAlert } from 'lucide-react'
import { Link, useLocation, useNavigate } from 'react-router-dom'
import type { Vehicle, VehicleType } from '@/types/vehicle.types'
import type { ApiError } from '@/types/api.types'
import type { Booking, RentalPurpose } from '@/types/booking.types'
import { useCreateBooking } from '@/features/bookings/hooks/useBookings'
import { useAuth } from '@/shared/contexts/AuthContext'
import { availabilityApi, pricingApi } from '@/features/vehicles/api/vehicle.api'
import { ROUTES } from '@/shared/constants'
import { Button } from '@/shared/components/ui/Button'
import { Dialog, DialogContent, DialogDescription, DialogTitle } from '@/shared/components/ui/Dialog'
import { BookingPriceSummary } from './BookingPriceSummary'
import { BookingDatesDelivery } from './BookingDatesDelivery'

const compatibleLicenseClasses: Record<VehicleType, ReadonlySet<string>> = {
  Car: new Set(['B1', 'B2', 'B', 'C', 'D1', 'D2', 'D', 'E', 'FC', 'IDP']),
  Motorbike: new Set(['A1', 'A2', 'A', 'IDP']),
}

const licenseRequirement: Record<VehicleType, string> = {
  Car: 'A verified car license (B1, B2, B, C, D1, D2, D, E, FC) or IDP is required.',
  Motorbike: 'A verified motorbike license (A1, A2, A) or IDP is required.',
}

function toDateInputValue(date: Date) {
  return `${date.getFullYear()}-${String(date.getMonth() + 1).padStart(2, '0')}-${String(date.getDate()).padStart(2, '0')}`
}

function addDaysToDateInput(value: string, days: number) {
  const date = new Date(`${value}T12:00:00`)
  date.setDate(date.getDate() + days)
  return toDateInputValue(date)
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

  const tomorrowDate = new Date()
  tomorrowDate.setDate(tomorrowDate.getDate() + 1)
  const tomorrow = toDateInputValue(tomorrowDate)
  const maxStartDate = addDaysToDateInput(toDateInputValue(new Date()), 30)
  const requestedStart = initialStartDate?.slice(0, 10)
  const initialStart = requestedStart && requestedStart >= tomorrow && requestedStart <= maxStartDate ? requestedStart : tomorrow
  const requestedEnd = initialEndDate?.slice(0, 10)

  const [startDate, setStartDate] = useState(initialStart)
  const [endDate, setEndDate] = useState(requestedEnd && requestedEnd > initialStart ? requestedEnd : addDaysToDateInput(initialStart, 2))
  const [pickupLocation, setPickupLocation] = useState('Vehicle rental station')
  const [purpose, setPurpose] = useState<RentalPurpose>('Personal')
  const [purposeNote, setPurposeNote] = useState('')
  const [bookingLicenseError, setBookingLicenseError] = useState(false)
  const rentalDays = Math.ceil((new Date(`${endDate}T00:00:00`).getTime() - new Date(`${startDate}T00:00:00`).getTime()) / 86_400_000)
  const validDates = startDate >= tomorrow && startDate <= maxStartDate && endDate > startDate && rentalDays <= 365
  const availability = useQuery({
    queryKey: ['vehicle-availability', vehicle?.id, startDate, endDate],
    queryFn: () => availabilityApi.check(vehicle!.id, startDate, endDate),
    enabled: !!vehicle && validDates && !isOwnerAccount,
    staleTime: 30_000,
  })
  const quote = useQuery({
    queryKey: ['vehicle-pricing-quote', vehicle?.id, startDate, endDate],
    queryFn: () => pricingApi.quote(vehicle!.id, startDate, endDate),
    enabled: !!vehicle && validDates,
    staleTime: 30_000,
  })
  const quoteErrorCode = isAxiosError<ApiError>(quote.error) ? quote.error.response?.data?.errorCode : undefined
  const quoteErrorMessage = quoteErrorCode === 'pricing.period_too_long'
    ? 'Rental periods can be at most 365 days. Choose an earlier return date.'
    : quoteErrorCode === 'pricing.amount_overflow'
      ? 'The rental total is above the supported amount. Choose a shorter period or contact support.'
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
  const start = new Date(startDate)
  const end = new Date(endDate)
  const diffTime = Math.max(0, end.getTime() - start.getTime())
  const totalDays = Math.max(1, Math.ceil(diffTime / (1000 * 60 * 60 * 24)))
  const rentalAmount = quote.data?.total.amount ?? totalDays * vehicle.pricePerDay
  const depositAmount = quote.data?.depositAmount.amount ?? vehicle.depositAmount
  const totalAmount = rentalAmount + depositAmount

  const requestLogin = () => {
    const previousState = location.state && typeof location.state === 'object' ? location.state : {}
    navigate(ROUTES.PROFILE_AUTH, {
      state: {
        from: {
          pathname: location.pathname,
          search: location.search,
          state: { ...previousState, pickupAt: startDate, returnAt: endDate, resumeBookingVehicleId: vehicle.id, resumeBookingVehicle: vehicle },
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
    if (!validDates || !pickupLocation.trim() || (purpose === 'Other' && !purposeNote.trim()) || eligibility.isLoading || eligibility.isError || !eligibility.data?.isEligible || incompatibleLicense || availability.isLoading || availability.data?.isAvailable === false || quote.isLoading || quote.isError) return

    setBookingLicenseError(false)
    createBooking(
      {
        vehicleId: vehicle.id,
        startDate,
        endDate,
        pickupLocation: pickupLocation.trim(),
        purpose,
        purposeNote: purpose === 'Other' ? purposeNote.trim() : undefined,
      },
      {
        onSuccess: (booking) => {
          onSuccess(booking)
          onClose()
        },
        onError: (error) => {
          if (isAxiosError<ApiError>(error) && error.response?.data?.errorCode === 'booking.incompatible_driver_license') {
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
              <DialogDescription className="sr-only">Choose rental dates, pickup location, and review the complete price before booking.</DialogDescription>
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
            startDate={startDate}
            endDate={endDate}
            tomorrow={tomorrow}
            maxStartDate={maxStartDate}
            pickupLocation={pickupLocation}
            onStartDateChange={setStartDate}
            onEndDateChange={setEndDate}
            onPickupLocationChange={setPickupLocation}
          />

          <div className="space-y-2">
            <label htmlFor="booking-purpose" className="block text-xs font-semibold text-foreground">Purpose of rental</label>
            <select id="booking-purpose" value={purpose} onChange={(event) => setPurpose(event.target.value as RentalPurpose)} className="h-11 w-full rounded-xl border border-border bg-background px-3 text-sm text-foreground">
              <option value="Personal">Personal</option><option value="Business">Business</option><option value="FamilyTrip">Family trip</option><option value="AirportTransfer">Airport transfer</option><option value="Event">Event</option><option value="Other">Other</option>
            </select>
            {purpose === 'Other' && <div><label htmlFor="booking-purpose-note" className="mb-1 block text-xs text-muted-foreground">Tell us the purpose</label><textarea id="booking-purpose-note" value={purposeNote} onChange={(event) => setPurposeNote(event.target.value.slice(0, 500))} maxLength={500} required rows={2} className="w-full rounded-xl border border-border bg-background p-3 text-sm text-foreground" placeholder="Reason for this rental"/><p className="mt-1 text-right text-[10px] text-muted-foreground">{purposeNote.length}/500</p></div>}
          </div>

          {/* Booking contact is managed by the user account API. */}
          {user && (
            <div className="rounded-xl border border-border bg-muted/30 px-3 py-2.5 text-[11px] text-muted-foreground">
              Booking contact: <strong className="text-foreground">{contact.data?.fullName || user.fullName}</strong>
              {contact.isLoading ? ' · Loading phone…' : contact.data?.phone ? ` · ${contact.data.phone}` : ''}
              {contact.isError && <span className="ml-1 text-destructive">· Could not load account contact.</span>}
            </div>
          )}

          {/* Pricing Breakdown */}
          <BookingPriceSummary
            totalDays={totalDays}
            rentalAmount={rentalAmount}
            depositAmount={depositAmount}
            totalAmount={totalAmount}
          />
          {validDates && quote.isLoading && <p className="text-xs text-muted-foreground">Calculating rental quote…</p>}
          {quote.isError && <p role="alert" className="text-xs font-medium text-destructive">{quoteErrorMessage} <button type="button" className="underline" onClick={() => void quote.refetch()}>Try again</button></p>}
          {endDate <= startDate && <p role="alert" className="text-xs font-medium text-destructive">Return date must be after pickup date.</p>}
          {endDate > startDate && rentalDays > 365 && <p role="alert" className="text-xs font-medium text-destructive">Rental periods can be at most 365 days.</p>}
          {startDate < tomorrow && <p role="alert" className="text-xs font-medium text-destructive">Pick-up date must be at least tomorrow.</p>}
          {startDate > maxStartDate && <p role="alert" className="text-xs font-medium text-destructive">Pick-up date must be within 30 days from today.</p>}
          {validDates && availability.isLoading && <p className="text-xs text-muted-foreground">Checking vehicle availability…</p>}
          {availability.data?.isAvailable === false && <p role="alert" className="text-xs font-medium text-destructive">{availability.data.conflictReason || 'This vehicle is not available for the selected dates.'}</p>}
          {availability.isError && <p role="alert" className="text-xs font-medium text-destructive">Could not check availability. <button type="button" className="underline" onClick={() => void availability.refetch()}>Try again</button></p>}
        </form>

        {/* Sticky Action Footer */}
        <div className="px-5 py-3 border-t border-border bg-background/95 backdrop-blur-sm shrink-0 safe-area-pb">
          {user ? (
            <Button
              form="booking-form"
              type="submit"
              loading={isPending}
              disabled={isOwnerAccount || !validDates || !pickupLocation.trim() || (purpose === 'Other' && !purposeNote.trim()) || eligibility.isLoading || eligibility.isError || !eligibility.data?.isEligible || incompatibleLicense || availability.isLoading || availability.isError || availability.data?.isAvailable === false || quote.isLoading || quote.isError}
              className="w-full h-12 rounded-xl bg-[#1a8a9d] hover:bg-[#147485] text-white font-bold text-sm shadow-md transition-all active-press"
            >
              Confirm Booking · {new Intl.NumberFormat('en-US').format(totalAmount)} VND
            </Button>
          ) : (
            <Button
              type="button"
              onClick={requestLogin}
              className="w-full h-12 rounded-xl bg-[#1a8a9d] hover:bg-[#147485] text-white font-bold text-sm shadow-md transition-all active-press flex items-center justify-center gap-2"
            >
              <LogIn className="size-4" />
              <span>Sign in to book · {new Intl.NumberFormat('en-US').format(totalAmount)} VND</span>
            </Button>
          )}
        </div>
      </DialogContent>
    </Dialog>
  )
}
