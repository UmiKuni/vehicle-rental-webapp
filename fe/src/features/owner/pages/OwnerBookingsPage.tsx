import { useState } from 'react'
import { Link } from 'react-router-dom'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { CalendarClock, ChevronLeft, ChevronRight, X } from 'lucide-react'
import { toast } from 'sonner'
import { ownerApi } from '../api/owner.api'
import type { OwnerBooking } from '../api/owner.api'
import { getErrorMessage } from '@/shared/lib/query-client'
import { Dialog, DialogContent, DialogDescription, DialogFooter, DialogHeader, DialogTitle } from '@/shared/components/ui/Dialog'

const pageSize = 20
const statusOptions = [
  ['', 'All statuses'], ['Pending', 'Pending'], ['Confirmed', 'Confirmed'], ['Paid', 'Paid'],
  ['InProgress', 'In progress'], ['Completed', 'Completed'], ['Cancelled', 'Cancelled'], ['Rejected', 'Rejected'], ['Expired', 'Expired'],
]
const money = (amount: number) => `${new Intl.NumberFormat('vi-VN').format(amount)} ₫`
const bookingStatusColors: Record<string, string> = {
  PENDING: 'bg-amber-100 text-amber-900',
  CONFIRMED: 'bg-teal-100 text-teal-900',
  PAID: 'bg-blue-100 text-blue-900',
  INPROGRESS: 'bg-violet-100 text-violet-900',
  COMPLETED: 'bg-emerald-100 text-emerald-900',
  CANCELLED: 'bg-rose-100 text-rose-900',
  REJECTED: 'bg-orange-100 text-orange-900',
  EXPIRED: 'bg-slate-200 text-slate-800',
}
type ReasonAction = 'reject' | 'owner-cancel'

export default function OwnerBookingsPage() {
  const queryClient = useQueryClient()
  const [page, setPage] = useState(1)
  const [status, setStatus] = useState('')
  const [selected, setSelected] = useState<OwnerBooking | null>(null)
  const [reasonAction, setReasonAction] = useState<ReasonAction | null>(null)
  const [reason, setReason] = useState('')
  const [reasonError, setReasonError] = useState('')
  const bookings = useQuery({ queryKey: ['owner', 'bookings', page, status], queryFn: () => ownerApi.getBookings(page, pageSize, status) })
  const detail = useQuery({ queryKey: ['owner', 'booking', selected?.id], queryFn: () => ownerApi.getBooking(selected!.id), enabled: !!selected })
  const renter = useQuery({ queryKey: ['public-renter-profile', detail.data?.customerId], queryFn: () => ownerApi.getPublicRenterProfile(detail.data!.customerId), enabled: !!detail.data?.customerId })
  const action = useMutation({
    mutationFn: async ({ bookingId, kind, reason }: { bookingId: string; kind: 'approve' | 'reject' | 'owner-cancel'; reason?: string }) =>
      kind === 'approve' ? ownerApi.approveBooking(bookingId) : kind === 'reject' ? ownerApi.rejectBooking(bookingId, reason ?? '') : ownerApi.ownerCancelBooking(bookingId, reason ?? ''),
    onSuccess: async (_response, variables) => {
      toast.success(variables.kind === 'approve' ? 'Booking approved. The customer can continue to payment.' : variables.kind === 'reject' ? 'Booking request rejected.' : 'Booking cancelled. Any payment refund will be handled by the backend.')
      setReasonAction(null)
      setReason('')
      setReasonError('')
      setSelected(null)
      await Promise.all([
        queryClient.invalidateQueries({ queryKey: ['owner', 'bookings'] }),
        queryClient.invalidateQueries({ queryKey: ['owner', 'booking'] }),
        queryClient.invalidateQueries({ queryKey: ['owner', 'revenue'] }),
      ])
    },
    onError: (error, variables) => {
      if (variables.kind === 'approve') toast.error(getErrorMessage(error))
      else setReasonError(getErrorMessage(error))
    },
  })
  const rows = bookings.data?.items ?? []
  const totalPages = Math.max(1, bookings.data?.totalPages ?? 1)

  const openReasonDialog = (kind: ReasonAction) => {
    setReasonAction(kind)
    setReason('')
    setReasonError('')
  }
  const closeReasonDialog = () => {
    if (action.isPending) return
    setReasonAction(null)
    setReason('')
    setReasonError('')
  }
  const submitReason = (event: React.FormEvent<HTMLFormElement>) => {
    event.preventDefault()
    if (!selected || !reasonAction || action.isPending) return
    const trimmed = reason.trim()
    if (!trimmed) return setReasonError('Enter a reason before continuing.')
    if (trimmed.length > 450) return setReasonError('Please keep the reason within 450 characters.')
    setReasonError('')
    action.mutate({ bookingId: selected.id, kind: reasonAction, reason: trimmed })
  }
  const selectedStatus = selected?.status.replace(/[_\s]/g, '').toUpperCase()

  return <div className="space-y-5">
    <div className="flex flex-wrap items-end justify-between gap-3"><div><p className="mb-1 text-xs font-bold uppercase tracking-[.16em] text-[#218276]">OWNER BOOKINGS</p><h2 className="m-0 text-2xl font-extrabold tracking-tight">Incoming requests</h2></div><label className="text-xs font-semibold text-[#61746c]">Status<select value={status} onChange={(event) => { setStatus(event.target.value); setPage(1) }} className="ml-2 h-10 rounded-lg border border-[#dce7e1] bg-white px-3 text-sm text-[#253732]">{statusOptions.map(([value, label]) => <option key={value} value={value}>{label}</option>)}</select></label></div>
    <section className="overflow-hidden rounded-2xl border border-[#e0e9e4] bg-white">
      {bookings.isPending ? <p className="p-5 text-sm text-[#71817a]">Loading booking requests…</p> : bookings.isError ? <div className="p-5"><p role="alert" className="text-sm text-red-700">Could not load owner bookings. Check the account role and connection.</p><button type="button" onClick={() => void bookings.refetch()} className="mt-2 text-sm font-bold text-[#21776e]">Retry</button></div> : rows.length === 0 ? <div className="p-10 text-center"><CalendarClock className="mx-auto text-[#90aaa0]" /><p className="mb-0 mt-3 text-sm font-semibold">No booking requests for this filter.</p></div> : <div className="divide-y divide-[#edf1ee]">{rows.map((booking) => <BookingRow key={booking.id} booking={booking} onOpen={() => setSelected(booking)} />)}</div>}
      {!bookings.isPending && !bookings.isError && totalPages > 1 && <div className="flex items-center justify-between border-t border-[#e8efeb] px-4 py-3"><span className="text-xs text-[#71817a]">Page {page} of {totalPages} · {bookings.data?.totalCount ?? 0} bookings</span><div className="flex gap-2"><button type="button" disabled={page <= 1} onClick={() => setPage((value) => Math.max(1, value - 1))} aria-label="Previous page" className="grid size-9 place-items-center rounded-lg border border-[#dce7e1] disabled:opacity-40"><ChevronLeft size={17} /></button><button type="button" disabled={page >= totalPages} onClick={() => setPage((value) => Math.min(totalPages, value + 1))} aria-label="Next page" className="grid size-9 place-items-center rounded-lg border border-[#dce7e1] disabled:opacity-40"><ChevronRight size={17} /></button></div></div>}
    </section>

    {selected && <div className="fixed inset-0 z-50 grid place-items-center bg-black/45 p-4" role="presentation" onMouseDown={(event) => { if (event.target === event.currentTarget && !action.isPending) setSelected(null) }}>
      <section role="dialog" aria-modal="true" aria-labelledby="owner-booking-title" className="max-h-[90dvh] w-full max-w-lg overflow-y-auto rounded-2xl bg-white p-5 shadow-2xl sm:p-6">
        <div className="flex items-start justify-between gap-4"><div><p className="mb-1 text-xs font-bold uppercase tracking-[.15em] text-[#218276]">BOOKING REQUEST</p><h3 id="owner-booking-title" className="m-0 text-xl font-extrabold">{selected.vehicleModel || 'Vehicle'} <span className="text-sm font-semibold text-[#74847d]">{selected.vehiclePlate}</span></h3></div><button type="button" onClick={() => setSelected(null)} disabled={action.isPending} aria-label="Close booking details" className="grid size-9 place-items-center rounded-lg border border-[#dce7e1]"><X size={17} /></button></div>
        {detail.isPending ? <p className="py-8 text-sm text-[#71817a]">Loading booking and renter details…</p> : detail.isError ? <div className="py-5"><p role="alert" className="text-sm text-red-700">Could not load booking details.</p><button type="button" onClick={() => void detail.refetch()} className="mt-2 text-sm font-bold text-[#21776e]">Retry</button></div> : detail.data && <>
          <div className="mt-5 grid grid-cols-2 gap-3 rounded-xl bg-[#f5f8f6] p-4 text-sm"><Info label="Renter" value={renter.data?.fullName || detail.data.customerName || 'Not provided'} /><Info label="Phone" value={detail.data.customerPhone || 'Not provided'} /><Info label="Pickup" value={new Date(detail.data.startTime).toLocaleString()} /><Info label="Return" value={new Date(detail.data.endTime).toLocaleString()} /><Info label="Pickup location" value={detail.data.pickupLocation || 'Not provided'} /><Info label="Status" value={detail.data.status} /><Info label="Purpose" value={`${detail.data.purpose || 'Personal'}${detail.data.purpose === 'Other' && detail.data.purposeNote ? ` — ${detail.data.purposeNote}` : ''}`} /><Info label="Rental" value={money(detail.data.totalRentAmount)} /><Info label="Security deposit" value={money(detail.data.securityDepositAmount)} /></div>
          {selected.status.toUpperCase() === 'PENDING' && <div className="mt-5 flex flex-col-reverse gap-2 sm:flex-row sm:justify-end"><button type="button" disabled={action.isPending} onClick={() => openReasonDialog('reject')} className="h-10 rounded-lg border border-red-200 px-4 text-sm font-bold text-red-700 disabled:opacity-50">Reject request</button><button type="button" disabled={action.isPending} onClick={() => action.mutate({ bookingId: selected.id, kind: 'approve' })} className="h-10 rounded-lg bg-[#20786d] px-4 text-sm font-bold text-white disabled:opacity-50">{action.isPending ? 'Saving…' : 'Approve booking'}</button></div>}
          {['CONFIRMED', 'PAID'].includes(selectedStatus ?? '') && <button type="button" disabled={action.isPending} onClick={() => openReasonDialog('owner-cancel')} className="mt-5 h-10 w-full rounded-lg border border-red-200 px-4 text-sm font-bold text-red-700 disabled:opacity-50">{action.isPending ? 'Saving…' : 'Cancel booking as owner'}</button>}
          {['PAID', 'INPROGRESS'].includes(selectedStatus ?? '') && <div className="mt-5 flex gap-2">{selectedStatus === 'PAID' && <Link to={`/owner/bookings/${selected.id}/pickup`} onClick={() => setSelected(null)} className="flex h-10 flex-1 items-center justify-center rounded-lg bg-[#20786d] text-sm font-bold text-white">Start pickup handover</Link>}{selectedStatus === 'INPROGRESS' && <Link to={`/owner/bookings/${selected.id}/return`} onClick={() => setSelected(null)} className="flex h-10 flex-1 items-center justify-center rounded-lg bg-[#20786d] text-sm font-bold text-white">Start return handover</Link>}</div>}
          {selectedStatus !== 'PENDING' && <p className="mb-0 mt-4 text-xs text-[#71817a]">This request has already moved past owner approval.</p>}
        </>}
      </section>
    </div>}
    <Dialog open={reasonAction !== null} onOpenChange={(open) => { if (!open) closeReasonDialog() }}>
      <DialogContent className="max-h-[90dvh] max-w-md overflow-y-auto">
        <form onSubmit={submitReason} className="space-y-5">
          <DialogHeader>
            <DialogTitle>{reasonAction === 'reject' ? 'Reject booking request?' : 'Cancel this booking?'}</DialogTitle>
            <DialogDescription className="pt-2 leading-6">{reasonAction === 'reject'
              ? 'Tell the customer why you cannot accept this request.'
              : 'Tell the customer why you are cancelling. If the booking was paid, the backend will calculate any refund and penalty.'}</DialogDescription>
          </DialogHeader>
          <label className="block text-sm font-semibold text-foreground">Reason
            <textarea value={reason} onChange={(event) => { setReason(event.target.value); setReasonError('') }} maxLength={450} rows={4} aria-invalid={!!reasonError} aria-describedby={reasonError ? 'owner-booking-reason-error' : undefined} placeholder="Write a short explanation" className="mt-2 w-full resize-y rounded-lg border border-border bg-background px-3 py-2.5 text-base font-normal outline-none focus:border-[#20786d]" />
          </label>
          <p className="-mt-4 text-right text-xs text-muted-foreground">{reason.length}/450</p>
          {reasonError && <p id="owner-booking-reason-error" role="alert" className="rounded-lg bg-red-50 p-3 text-sm text-red-700">{reasonError}</p>}
          <DialogFooter className="gap-2">
            <button type="button" disabled={action.isPending} onClick={closeReasonDialog} className="min-h-11 rounded-lg border border-border px-4 text-sm font-semibold text-foreground disabled:opacity-50">Keep booking</button>
            <button type="submit" disabled={action.isPending} className="min-h-11 rounded-lg bg-red-600 px-4 text-sm font-bold text-white disabled:opacity-50">{action.isPending ? 'Saving…' : reasonAction === 'reject' ? 'Reject request' : 'Cancel booking'}</button>
          </DialogFooter>
        </form>
      </DialogContent>
    </Dialog>
  </div>
}

function BookingRow({ booking, onOpen }: { booking: OwnerBooking; onOpen: () => void }) {
  return <button type="button" onClick={onOpen} className="flex w-full flex-col gap-3 px-4 py-4 text-left hover:bg-[#f8faf9] sm:flex-row sm:items-center sm:px-5">
    <span className="min-w-0 w-full flex-1">
      <span className="block truncate text-sm font-bold">{booking.vehicleModel || 'Vehicle booking'} <span className="font-medium text-[#74847d]">· {booking.vehiclePlate || 'No plate'}</span></span>
      <span className="mt-1 block text-xs text-[#71817a]">{new Date(booking.startTime).toLocaleDateString()} – {new Date(booking.endTime).toLocaleDateString()}</span>
    </span>
    <span className="ml-auto grid grid-cols-[7rem_7.5rem] items-center gap-2 sm:ml-0">
      <span className="whitespace-nowrap text-right text-xs font-bold tabular-nums">{money(booking.totalAmount)}</span>
      <BookingStatusTag status={booking.status} />
    </span>
  </button>
}

function BookingStatusTag({ status }: { status: string }) {
  const normalized = status.replace(/[_\s-]/g, '').toUpperCase()
  const label = normalized === 'INPROGRESS' ? 'IN PROGRESS' : status.replace(/[_-]/g, ' ').toUpperCase()
  return <span className={`inline-flex min-h-7 w-[7.5rem] items-center justify-center rounded-full px-2 text-center text-[10px] font-extrabold tracking-wide ${bookingStatusColors[normalized] ?? 'bg-slate-100 text-slate-800'}`}>{label}</span>
}

function Info({ label, value }: { label: string; value: string }) {
  return <div className="min-w-0"><p className="m-0 text-[10px] font-bold uppercase tracking-wide text-[#7b8d85]">{label}</p><p className="mb-0 mt-1 break-words text-xs font-semibold text-[#293b35]">{value}</p></div>
}
