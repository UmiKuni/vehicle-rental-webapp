import { useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { LifeBuoy, MessageCircle, Send, ShieldCheck } from 'lucide-react'
import { useAuth } from '@/shared/contexts/AuthContext'
import { getErrorMessage } from '@/shared/lib/query-client'
import { supportApi } from '../api/support.api'
import { useSupportRealtime } from '../useSupportRealtime'

const dateTime = (value: string) => new Date(value).toLocaleString(undefined, { dateStyle: 'medium', timeStyle: 'short' })
const statusLabel = (status: string) => status === 'InProgress' ? 'In progress' : status
const connectionLabel = {
  connecting: 'Connecting to live chat…',
  connected: 'Live chat connected',
  reconnecting: 'Reconnecting to live chat…',
  disconnected: 'Live chat offline',
}

export default function SupportPage() {
  const client = useQueryClient()
  const { user } = useAuth()
  const connectionState = useSupportRealtime(user?.id)
  const isOwner = user?.role === 'OWNER'
  const [selectedId, setSelectedId] = useState('')
  const [bookingId, setBookingId] = useState('')
  const [initialMessage, setInitialMessage] = useState('')
  const [initialFile, setInitialFile] = useState<File | null>(null)
  const [reply, setReply] = useState('')
  const [replyFile, setReplyFile] = useState<File | null>(null)
  const [evidenceError, setEvidenceError] = useState('')
  const [showNewTicket, setShowNewTicket] = useState(false)
  const tickets = useQuery({ queryKey: ['support', 'tickets'], queryFn: supportApi.getTickets })
  const bookings = useQuery({ queryKey: ['support', 'bookings', isOwner], queryFn: () => supportApi.getBookings(isOwner) })
  const selected = useQuery({ queryKey: ['support', 'ticket', selectedId], queryFn: () => supportApi.getTicket(selectedId), enabled: !!selectedId })
  const open = useMutation({
    mutationFn: async () => {
      const evidence = initialFile ? await supportApi.uploadEvidence(initialFile) : undefined
      return supportApi.openTicket(bookingId, initialMessage, evidence?.storageKey)
    },
    onSuccess: async (ticket) => {
      setInitialMessage('')
      setInitialFile(null)
      setBookingId('')
      setShowNewTicket(false)
      setSelectedId(ticket.ticketId)
      await client.invalidateQueries({ queryKey: ['support', 'tickets'] })
    },
  })
  const send = useMutation({
    mutationFn: async () => {
      const evidence = replyFile ? await supportApi.uploadEvidence(replyFile) : undefined
      return supportApi.addMessage(selectedId, reply, evidence?.storageKey)
    },
    onSuccess: async (ticket) => {
      setReply('')
      setReplyFile(null)
      client.setQueryData(['support', 'ticket', selectedId], ticket)
      await client.invalidateQueries({ queryKey: ['support', 'tickets'] })
    },
  })
  const current = selected.data
  const bookingsById = new Map((bookings.data ?? []).map((booking) => [booking.id, booking]))
  const openEvidence = async (messageId: string) => {
    setEvidenceError('')
    const popup = window.open('about:blank', '_blank')
    try {
      const url = await supportApi.getEvidenceUrl(selectedId, messageId)
      if (popup) popup.location.href = url
      else window.location.assign(url)
    } catch (error) { popup?.close(); setEvidenceError(getErrorMessage(error)) }
  }

  return <div className="space-y-5 px-4 pb-28 pt-5 sm:px-6">
    <header className="flex flex-wrap items-end justify-between gap-3"><div><p className="m-0 text-xs font-bold uppercase tracking-[.16em] text-[#18869a]">HELP CENTER</p><h1 className="mb-0 mt-1 text-2xl font-extrabold tracking-tight text-foreground">Support</h1><p className="mb-0 mt-1 text-sm text-muted-foreground">Get help with a rental and keep the conversation in one place.</p></div><button type="button" onClick={() => setShowNewTicket((value) => !value)} className="inline-flex h-10 items-center gap-2 rounded-xl bg-[#1a8a9d] px-4 text-xs font-bold text-white hover:bg-[#147485]"><MessageCircle size={15} />New request</button></header>

    <p role="status" aria-live="polite" className="m-0 text-xs text-muted-foreground">{connectionLabel[connectionState]}</p>

    {showNewTicket && <section className="space-y-3 rounded-2xl border border-border bg-card p-4 sm:p-5"><div><h2 className="m-0 text-sm font-bold text-foreground">Start a support request</h2><p className="mb-0 mt-1 text-xs text-muted-foreground">Choose one of your bookings so support can review the right trip.</p></div><label className="block text-xs font-semibold text-foreground">Booking<select value={bookingId} onChange={(event) => setBookingId(event.target.value)} className="mt-1.5 h-11 w-full rounded-xl border border-border bg-background px-3 text-sm"><option value="">Select a booking</option>{(bookings.data ?? []).map((booking) => <option key={booking.id} value={booking.id}>{booking.vehicleModel || 'Vehicle'} · {booking.vehiclePlate || booking.id.slice(0, 8)} · {new Date(booking.startTime).toLocaleDateString()}</option>)}</select></label><label className="block text-xs font-semibold text-foreground">What do you need help with?<textarea value={initialMessage} onChange={(event) => setInitialMessage(event.target.value)} maxLength={4000} rows={4} placeholder="Describe the issue and include useful details…" className="mt-1.5 w-full resize-y rounded-xl border border-border bg-background px-3 py-2.5 text-sm font-normal outline-none focus:border-[#1a8a9d]" /></label><label className="block text-xs font-semibold text-foreground">Evidence (optional)<input type="file" accept="image/jpeg,image/png,image/webp,application/pdf" onChange={(event) => setInitialFile(event.target.files?.[0] ?? null)} className="mt-1.5 block w-full text-xs" /></label>{initialFile && <p className="m-0 text-xs text-muted-foreground">Attached: {initialFile.name}</p>}{bookings.isError && <p role="alert" className="m-0 text-xs text-destructive">Could not load your bookings. Retry loading bookings before opening a ticket.</p>}{open.isError && <p role="alert" className="m-0 text-xs text-destructive">{getErrorMessage(open.error)}</p>}<div className="flex justify-end"><button type="button" disabled={!bookingId || !initialMessage.trim() || open.isPending} onClick={() => open.mutate()} className="inline-flex h-10 items-center gap-2 rounded-xl bg-[#1a8a9d] px-4 text-xs font-bold text-white disabled:opacity-50"><Send size={14} />{open.isPending ? 'Sending…' : 'Send request'}</button></div></section>}

    <div className="grid gap-4 lg:grid-cols-[minmax(260px,.8fr)_minmax(0,1.4fr)]">
      <section className="overflow-hidden rounded-2xl border border-border bg-card"><div className="border-b border-border px-4 py-3"><h2 className="m-0 text-sm font-bold">Your requests</h2></div>{tickets.isPending ? <p className="p-4 text-sm text-muted-foreground">Loading requests…</p> : tickets.isError ? <div className="p-4"><p role="alert" className="text-sm text-destructive">Could not load support requests.</p><button type="button" onClick={() => void tickets.refetch()} className="text-xs font-bold text-[#1a8a9d]">Try again</button></div> : tickets.data.length === 0 ? <div className="px-5 py-10 text-center"><LifeBuoy className="mx-auto text-muted-foreground" size={24} /><p className="mb-0 mt-3 text-sm font-semibold">No support requests yet</p><p className="mb-0 mt-1 text-xs text-muted-foreground">Open one if a rental needs attention.</p></div> : <div className="divide-y divide-border">{tickets.data.map((ticket) => { const booking = bookingsById.get(ticket.bookingId); return <button key={ticket.ticketId} type="button" onClick={() => setSelectedId(ticket.ticketId)} className={`w-full px-4 py-3 text-left transition hover:bg-muted/50 ${selectedId === ticket.ticketId ? 'bg-[#eaf6f4]' : ''}`}><span className="flex items-center justify-between gap-2"><strong className="truncate text-xs">{booking?.vehicleModel || 'Rental support'} · {booking?.vehiclePlate || ticket.bookingId.slice(0, 8)}</strong><span className="shrink-0 rounded-full bg-muted px-2 py-1 text-[10px] font-bold">{statusLabel(ticket.status)}</span></span><span className="mt-1 block truncate text-xs text-muted-foreground">{ticket.messages.at(-1)?.content ?? 'No messages'}</span><span className="mt-1 block text-[10px] text-muted-foreground">Updated {dateTime(ticket.updatedAt)}</span></button> })}</div>}</section>

      <section className="flex min-h-[360px] flex-col overflow-hidden rounded-2xl border border-border bg-card">{!selectedId ? <div className="grid flex-1 place-items-center p-8 text-center"><div><ShieldCheck className="mx-auto text-[#1a8a9d]" size={30} /><p className="mb-0 mt-3 text-sm font-bold">Select a request</p><p className="mb-0 mt-1 text-xs text-muted-foreground">Your messages and support updates will appear here.</p></div></div> : selected.isPending ? <p className="p-5 text-sm text-muted-foreground">Loading conversation…</p> : selected.isError || !current ? <div className="p-5"><p role="alert" className="text-sm text-destructive">Could not load this conversation.</p><button type="button" onClick={() => void selected.refetch()} className="text-xs font-bold text-[#1a8a9d]">Try again</button></div> : <><header className="border-b border-border px-4 py-3"><h2 className="m-0 text-sm font-bold">{bookingsById.get(current.bookingId)?.vehicleModel || 'Rental support'} · {bookingsById.get(current.bookingId)?.vehiclePlate || current.bookingId.slice(0, 8)}</h2><p className="mb-0 mt-1 text-xs text-muted-foreground">{statusLabel(current.status)} · Opened {dateTime(current.createdAt)}</p></header><div className="flex-1 space-y-3 overflow-y-auto p-4">{current.messages.map((message) => { const ownMessage = message.senderId === user?.id; return <div key={message.messageId} className={`flex ${ownMessage ? 'justify-end' : 'justify-start'}`}><article className={`max-w-[88%] rounded-2xl px-3.5 py-2.5 ${ownMessage ? 'bg-[#1a8a9d] text-white' : 'bg-muted text-foreground'}`}><p className="m-0 whitespace-pre-wrap text-sm">{message.content}</p>{message.attachmentKey && <button type="button" onClick={() => void openEvidence(message.messageId)} className="mb-0 mt-2 block text-[10px] font-semibold underline">Open attached evidence</button>}<time className="mt-1.5 block text-[10px] opacity-70">{dateTime(message.createdAt)}</time></article></div> })}{current.status === 'Resolved' && <div className="rounded-xl border border-emerald-500/20 bg-emerald-500/5 p-3 text-xs"><strong>Resolution: {current.depositToCustomerPercent}% of deposit to customer</strong>{current.resolutionNote && <p className="mb-0 mt-1 whitespace-pre-wrap text-muted-foreground">{current.resolutionNote}</p>}</div>}</div>{current.status !== 'Resolved' ? <form onSubmit={(event) => { event.preventDefault(); if (reply.trim()) send.mutate() }} className="flex gap-2 border-t border-border p-3"><div className="min-w-0 flex-1"><textarea aria-label="Reply to support" value={reply} onChange={(event) => setReply(event.target.value)} maxLength={4000} rows={2} placeholder="Write a reply…" className="min-h-11 w-full resize-y rounded-xl border border-border bg-background px-3 py-2 text-sm outline-none focus:border-[#1a8a9d]" /><label className="mt-1 block text-[10px] text-muted-foreground">Attach evidence <input type="file" accept="image/jpeg,image/png,image/webp,application/pdf" onChange={(event) => setReplyFile(event.target.files?.[0] ?? null)} /></label>{replyFile && <span className="text-[10px] text-muted-foreground">{replyFile.name}</span>}</div><button type="submit" disabled={!reply.trim() || send.isPending} aria-label="Send reply" className="grid size-11 shrink-0 place-items-center rounded-xl bg-[#1a8a9d] text-white disabled:opacity-50"><Send size={16} /></button></form> : <p className="m-0 border-t border-border p-3 text-center text-xs text-muted-foreground">This request is resolved and closed to new replies.</p>}{evidenceError && <p role="alert" className="m-0 px-3 pb-2 text-xs text-destructive">Could not open evidence: {evidenceError}</p>}{send.isError && <p role="alert" className="m-0 px-3 pb-3 text-xs text-destructive">{getErrorMessage(send.error)}</p>}</>}</section>
    </div>
  </div>
}
