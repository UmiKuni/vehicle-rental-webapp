import { useState } from 'react'
import { Link, useParams } from 'react-router-dom'
import { useMutation, useQueryClient } from '@tanstack/react-query'
import { AlertTriangle, ArrowLeft, CarFront, Motorbike } from 'lucide-react'
import { useBooking, useCancelBooking } from '../hooks/useBookings'
import { RentalJourney } from '../components/RentalJourney'
import { CardSkeleton } from '@/shared/components/common/Skeleton'
import { ErrorState } from '@/shared/components/common/StateViews'
import { Dialog, DialogContent, DialogDescription, DialogFooter, DialogHeader, DialogTitle } from '@/shared/components/ui/Dialog'
import { ROUTES } from '@/shared/constants'
import { reviewApi } from '@/features/vehicles/api/review.api'
import { getErrorMessage } from '@/shared/lib/query-client'
import type { Booking, BookingStatus } from '@/types/booking.types'
import { toast } from 'sonner'

const dateTime = new Intl.DateTimeFormat('en-GB', {
  timeZone: 'Asia/Ho_Chi_Minh', day: 'numeric', month: 'short', year: 'numeric',
  hour: '2-digit', minute: '2-digit', hour12: false,
})
const money = (amount: number) => `${new Intl.NumberFormat('en-US').format(amount)} VND`
const statusTone: Record<BookingStatus, string> = {
  PENDING: 'bg-amber-500/10 text-amber-700 dark:text-amber-400',
  CONFIRMED: 'bg-emerald-500/10 text-emerald-700 dark:text-emerald-400',
  PAID: 'bg-emerald-500/10 text-emerald-700 dark:text-emerald-400',
  ACTIVE: 'bg-cyan-500/10 text-cyan-700 dark:text-cyan-400',
  IN_PROGRESS: 'bg-cyan-500/10 text-cyan-700 dark:text-cyan-400',
  COMPLETED: 'bg-zinc-500/10 text-zinc-700 dark:text-zinc-400',
  CANCELLED: 'bg-red-500/10 text-red-700 dark:text-red-400',
  REJECTED: 'bg-red-500/10 text-red-700 dark:text-red-400',
  EXPIRED: 'bg-zinc-500/10 text-zinc-700 dark:text-zinc-400',
}

function rentalDuration(booking: Booking) {
  return booking.totalHours % 24 === 0
    ? `${booking.totalHours / 24} ${booking.totalHours === 24 ? 'day' : 'days'}`
    : `${booking.totalHours} ${booking.totalHours === 1 ? 'hour' : 'hours'}`
}

function purposeLabel(booking: Booking) {
  const label = booking.purpose === 'FamilyTrip' ? 'Family trip'
    : booking.purpose === 'AirportTransfer' ? 'Airport transfer'
      : booking.purpose || 'Personal'
  return booking.purpose === 'Other' && booking.purposeNote ? `${label} · ${booking.purposeNote}` : label
}

export default function BookingDetailPage() {
  const { bookingId } = useParams()
  const queryClient = useQueryClient()
  const [rating, setRating] = useState(5)
  const [review, setReview] = useState('')
  const [reviewSubmitted, setReviewSubmitted] = useState(false)
  const [cancelOpen, setCancelOpen] = useState(false)
  const { data: booking, isLoading, isError, refetch } = useBooking(bookingId)
  const { mutate: cancelBooking, isPending: cancelling } = useCancelBooking()
  const submitReview = useMutation({
    mutationFn: () => reviewApi.createForBooking(bookingId!, rating, review),
    onSuccess: () => {
      toast.success('Review submitted.')
      setReviewSubmitted(true)
      setReview('')
      void queryClient.invalidateQueries({ queryKey: ['vehicle-reviews', booking?.vehicleId] })
      void queryClient.invalidateQueries({ queryKey: ['vehicle-rating-summary', booking?.vehicleId] })
    },
    onError: (error) => toast.error(getErrorMessage(error)),
  })

  const canCancel = booking && ['PENDING', 'CONFIRMED', 'PAID'].includes(booking.status)
  const hasAction = booking && (canCancel || ['CONFIRMED', 'PAID', 'ACTIVE', 'IN_PROGRESS', 'COMPLETED'].includes(booking.status))

  return (
    <main className="mx-auto max-w-2xl px-4 pb-28 pt-5">
      <Link to={ROUTES.BOOKINGS} className="inline-flex min-h-10 items-center gap-2 text-xs font-semibold text-muted-foreground hover:text-foreground">
        <ArrowLeft size={16} aria-hidden="true" /> My trips
      </Link>
      {isLoading && <CardSkeleton />}
      {isError && <ErrorState message="Booking details could not be loaded." onRetry={() => void refetch()} />}
      {!isLoading && !isError && booking && <>
        <header className="border-b border-border pb-5 pt-2">
          <p className="text-[11px] font-semibold uppercase tracking-[0.14em] text-[#1a8a9d]">Trip {booking.bookingCode}</p>
          <div className="mt-1 flex items-start justify-between gap-3">
            <h1 className="text-2xl font-bold tracking-tight text-foreground">Trip details</h1>
            <span className={`shrink-0 rounded-full px-3 py-1.5 text-[11px] font-bold uppercase ${statusTone[booking.status]}`}>
              {booking.status.replace(/_/g, ' ')}
            </span>
          </div>
          <div className="mt-5 flex items-center gap-3">
            {booking.vehicle.imageUrl
              ? <img src={booking.vehicle.imageUrl} alt={booking.vehicle.name} className="size-16 shrink-0 rounded-xl object-cover" />
              : <span className="grid size-16 shrink-0 place-items-center rounded-xl bg-muted text-muted-foreground">{booking.vehicleType === 'Motorbike' ? <Motorbike size={27} aria-hidden="true" /> : <CarFront size={27} aria-hidden="true" />}</span>}
            <div className="min-w-0">
              <h2 className="truncate text-base font-bold text-foreground">{booking.vehicle.name || 'Your vehicle'}</h2>
              <p className="mt-1 text-xs text-muted-foreground">{booking.vehicleType} · {rentalDuration(booking)}</p>
            </div>
          </div>
        </header>

        <RentalJourney booking={booking} />

        <section aria-labelledby="trip-schedule-heading" className="border-b border-border py-5">
          <h2 id="trip-schedule-heading" className="text-base font-bold text-foreground">Rental schedule</h2>
          <dl className="mt-3 divide-y divide-border/60 text-sm">
            <div className="flex justify-between gap-4 py-3"><dt className="text-muted-foreground">Pick up</dt><dd className="text-right font-semibold text-foreground">{dateTime.format(new Date(booking.startDate))}</dd></div>
            <div className="flex justify-between gap-4 py-3"><dt className="text-muted-foreground">Return</dt><dd className="text-right font-semibold text-foreground">{dateTime.format(new Date(booking.endDate))}</dd></div>
            <div className="flex justify-between gap-4 py-3"><dt className="text-muted-foreground">Pickup station</dt><dd className="max-w-[65%] text-right font-semibold text-foreground">{booking.pickupLocation || 'To be confirmed'}</dd></div>
            <div className="flex justify-between gap-4 py-3"><dt className="text-muted-foreground">Purpose</dt><dd className="max-w-[65%] text-right font-semibold text-foreground">{purposeLabel(booking)}</dd></div>
          </dl>
          <p className="mt-1 text-[11px] text-muted-foreground">All times are shown in Vietnam time.</p>
        </section>

        <section aria-labelledby="trip-price-heading" className="border-b border-border py-5">
          <h2 id="trip-price-heading" className="text-base font-bold text-foreground">Price details</h2>
          <dl className="mt-3 space-y-3 text-sm">
            <div className="flex justify-between gap-3"><dt className="text-muted-foreground">Rental amount</dt><dd className="font-semibold text-foreground">{money(booking.totalAmount)}</dd></div>
            <div className="flex justify-between gap-3"><dt className="text-muted-foreground">Security deposit</dt><dd className="font-semibold text-foreground">{money(booking.depositAmount)}</dd></div>
            <div className="flex justify-between gap-3 border-t border-border pt-3 font-bold"><dt>Total payment</dt><dd className="text-[#1a8a9d]">{money(booking.totalAmount + booking.depositAmount)}</dd></div>
          </dl>
        </section>

        {hasAction && <section aria-labelledby="trip-actions-heading" className="border-b border-border py-5">
          <h2 id="trip-actions-heading" className="text-base font-bold text-foreground">Trip actions</h2>
          <div className="mt-3 flex flex-wrap gap-2">
            {booking.status === 'CONFIRMED' && <Link to={`/bookings/${booking.id}/payment`} className="inline-flex min-h-11 items-center justify-center rounded-xl bg-[#1a8a9d] px-4 text-sm font-bold text-white hover:bg-[#147485]">Pay now</Link>}
            {booking.status === 'PAID' && <Link to={`/bookings/${booking.id}/pickup`} className="inline-flex min-h-11 items-center justify-center rounded-xl bg-[#1a8a9d] px-4 text-sm font-bold text-white hover:bg-[#147485]">Pickup inspection</Link>}
            {(booking.status === 'ACTIVE' || booking.status === 'IN_PROGRESS') && <Link to={`/bookings/${booking.id}/return`} className="inline-flex min-h-11 items-center justify-center rounded-xl bg-[#1a8a9d] px-4 text-sm font-bold text-white hover:bg-[#147485]">Return inspection</Link>}
            {booking.status === 'COMPLETED' && <Link to={`/bookings/${booking.id}/settlement`} className="inline-flex min-h-11 items-center justify-center rounded-xl border border-border px-4 text-sm font-semibold text-foreground hover:bg-muted">Settlement &amp; deposit refund</Link>}
            {canCancel && <button type="button" onClick={() => setCancelOpen(true)} className="min-h-11 rounded-xl px-4 text-sm font-semibold text-red-600 hover:bg-red-500/10">Cancel booking</button>}
          </div>
        </section>}

        {booking.status === 'COMPLETED' && !reviewSubmitted && <section aria-labelledby="trip-review-heading" className="py-5">
          <h2 id="trip-review-heading" className="text-base font-bold text-foreground">Review this trip</h2>
          <p className="mt-1 text-xs text-muted-foreground">Your feedback helps other renters make a decision.</p>
          <form onSubmit={(event) => { event.preventDefault(); if (!review.trim() || submitReview.isPending) return; submitReview.mutate() }} className="mt-4 space-y-3">
            <label className="block space-y-1"><span className="text-xs font-semibold text-foreground">Rating</span><select value={rating} onChange={(event) => setRating(Number(event.target.value))} className="h-11 w-full rounded-xl border border-border bg-background px-3 text-sm"><option value={5}>5 — Excellent</option><option value={4}>4 — Good</option><option value={3}>3 — Average</option><option value={2}>2 — Poor</option><option value={1}>1 — Very poor</option></select></label>
            <label className="block space-y-1"><span className="text-xs font-semibold text-foreground">Comment</span><textarea value={review} onChange={(event) => setReview(event.target.value)} required maxLength={2000} rows={3} className="w-full rounded-xl border border-border bg-background px-3 py-2 text-sm" placeholder="Share your experience" /></label>
            <button type="submit" disabled={submitReview.isPending || !review.trim()} className="min-h-11 rounded-xl bg-[#1a8a9d] px-5 text-sm font-bold text-white disabled:opacity-50">{submitReview.isPending ? 'Submitting…' : 'Submit review'}</button>
          </form>
        </section>}
        {booking.status === 'COMPLETED' && reviewSubmitted && <p className="py-5 text-sm text-emerald-700">Thanks for sharing your review.</p>}

        <Dialog open={cancelOpen} onOpenChange={setCancelOpen}>
          <DialogContent className="max-w-md">
            <DialogHeader>
              <div className="mb-2 flex size-10 items-center justify-center rounded-xl bg-red-500/10 text-red-600"><AlertTriangle size={20} aria-hidden="true" /></div>
              <DialogTitle>Cancel booking {booking.bookingCode}?</DialogTitle>
              <DialogDescription className="pt-2 leading-6">This stops the rental request. The backend will calculate any cancellation fee and refund from the booking timing and policy. Updated totals will appear in your booking after cancellation.</DialogDescription>
            </DialogHeader>
            <DialogFooter className="mt-6">
              <button type="button" onClick={() => setCancelOpen(false)} className="min-h-11 rounded-lg border border-border px-4 text-sm font-semibold text-foreground hover:bg-muted">Keep booking</button>
              <button type="button" onClick={() => cancelBooking(booking.id, { onSuccess: () => setCancelOpen(false) })} disabled={cancelling} className="min-h-11 rounded-lg bg-red-600 px-4 text-sm font-bold text-white hover:bg-red-700 disabled:opacity-50">{cancelling ? 'Cancelling…' : 'Cancel booking'}</button>
            </DialogFooter>
          </DialogContent>
        </Dialog>
      </>}
    </main>
  )
}
