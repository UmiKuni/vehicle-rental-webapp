import { useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { Check, ChevronLeft, ChevronRight, LifeBuoy, Send } from 'lucide-react'
import apiClient from '@/shared/lib/axios'
import { useAuth } from '@/shared/contexts/AuthContext'
import { getErrorMessage } from '@/shared/lib/query-client'
import { useSupportRealtime } from '../useSupportRealtime'

type TicketStatus = 'Open' | 'InProgress' | 'Resolved'
interface TicketMessage { messageId: string; senderId: string; content: string; attachmentKey?: string | null; createdAt: string }
interface SupportTicket {
  ticketId: string
  bookingId: string
  reporterId: string
  status: TicketStatus
  depositToCustomerPercent?: number | null
  resolutionNote?: string | null
  createdAt: string
  updatedAt: string
  messages: TicketMessage[]
}
interface TicketsPage { items: SupportTicket[]; totalCount: number; page: number; pageSize: number; totalPages: number }
type FilterStatus = 'all' | TicketStatus

const dateTime = (value: string) => new Date(value).toLocaleString(undefined, { dateStyle: 'medium', timeStyle: 'short' })
const statusTone = (status: TicketStatus) => status === 'Open' ? 'bg-amber-50 text-amber-800' : status === 'InProgress' ? 'bg-blue-50 text-blue-800' : 'bg-emerald-50 text-emerald-800'
const connectionLabel = {
  connecting: 'Connecting to live chat…',
  connected: 'Live chat connected',
  reconnecting: 'Reconnecting to live chat…',
  disconnected: 'Live chat offline',
}

export default function SupportTicketsPage() {
  const client = useQueryClient()
  const { user } = useAuth()
  const connectionState = useSupportRealtime(user?.userId)
  const [filter, setFilter] = useState<FilterStatus>('Open')
  const [page, setPage] = useState(1)
  const [selectedId, setSelectedId] = useState('')
  const [reply, setReply] = useState('')
  const [replyFile, setReplyFile] = useState<File | null>(null)
  const [evidenceError, setEvidenceError] = useState('')
  const [refundPercent, setRefundPercent] = useState('100')
  const [resolutionNote, setResolutionNote] = useState('')
  const tickets = useQuery({
    queryKey: ['admin', 'support', filter, page],
    queryFn: async () => (await apiClient.get<TicketsPage>('/support/admin/tickets', { params: { status: filter === 'all' ? undefined : filter, page, pageSize: 20 } })).data,
  })
  const selected = useQuery({
    queryKey: ['admin', 'support', 'ticket', selectedId],
    queryFn: async () => (await apiClient.get<SupportTicket>(`/support/tickets/${encodeURIComponent(selectedId)}`)).data,
    enabled: !!selectedId,
  })
  const invalidate = async () => Promise.all([
    client.invalidateQueries({ queryKey: ['admin', 'support'] }),
    client.invalidateQueries({ queryKey: ['admin', 'support', 'ticket', selectedId] }),
  ])
  const review = useMutation({
    mutationFn: async () => apiClient.put(`/support/tickets/${encodeURIComponent(selectedId)}/review`),
    onSuccess: invalidate,
  })
  const send = useMutation({
    mutationFn: async () => {
      let attachmentKey: string | undefined
      if (replyFile) {
        const form = new FormData()
        form.append('file', replyFile)
        attachmentKey = (await apiClient.post<{ storageKey: string }>('/support/evidence', form)).data.storageKey
      }
      return (await apiClient.post<SupportTicket>(`/support/tickets/${encodeURIComponent(selectedId)}/messages`, { content: reply.trim(), attachmentKey: attachmentKey ?? null })).data
    },
    onSuccess: async (ticket) => { setReply(''); setReplyFile(null); client.setQueryData(['admin', 'support', 'ticket', selectedId], ticket); await invalidate() },
  })
  const resolve = useMutation({
    mutationFn: async () => (await apiClient.put<SupportTicket>(`/support/tickets/${encodeURIComponent(selectedId)}/resolve`, { depositToCustomerPercent: Number(refundPercent), note: resolutionNote.trim() })).data,
    onSuccess: async (ticket) => { client.setQueryData(['admin', 'support', 'ticket', selectedId], ticket); setResolutionNote(''); await invalidate() },
  })
  const current = selected.data
  const totalPages = Math.max(1, tickets.data?.totalPages ?? 1)
  const openEvidence = async (messageId: string) => {
    setEvidenceError('')
    const popup = window.open('about:blank', '_blank')
    try {
      const url = (await apiClient.get<{ accessUrl: string }>(`/support/tickets/${encodeURIComponent(selectedId)}/messages/${encodeURIComponent(messageId)}/evidence`)).data.accessUrl
      if (popup) popup.location.href = url
      else window.location.assign(url)
    } catch (error) { popup?.close(); setEvidenceError(getErrorMessage(error)) }
  }

  return <div className="space-y-4">
    <div className="flex flex-wrap items-end justify-between gap-3"><div><p className="mb-1.5 text-[10px] font-extrabold tracking-[.14em] text-[#178b8d]">CUSTOMER CARE</p><h1 className="m-0 text-[27px] font-extrabold leading-tight tracking-[-.04em] text-[#172725] sm:text-[30px]">Support tickets</h1><p className="mb-0 mt-1.5 text-[14px] font-semibold text-[#64736f]">Review trip disputes, reply to both parties, and record deposit outcomes.</p></div><label className="text-xs font-semibold text-[#6f7d74]">Status<select aria-label="Filter tickets by status" value={filter} onChange={(event) => { setFilter(event.target.value as FilterStatus); setPage(1); setSelectedId('') }} className="ml-2 h-9 rounded-lg border border-[#dce5df] bg-white px-3 text-xs font-semibold text-[#263733]"><option value="Open">Open</option><option value="InProgress">In progress</option><option value="Resolved">Resolved</option><option value="all">All tickets</option></select></label></div>

    <p role="status" aria-live="polite" className="m-0 text-xs text-[#71817a]">{connectionLabel[connectionState]}</p>
    <div className="grid gap-4 xl:grid-cols-[minmax(280px,.8fr)_minmax(0,1.5fr)]">
      <section className="overflow-hidden rounded-2xl border border-[#e3e9e9] bg-white"><div className="flex items-center justify-between border-b border-[#e8eeea] px-4 py-3"><h2 className="m-0 text-sm font-bold text-[#263630]">Inbox</h2><span className="text-xs text-[#71817a]">{tickets.data?.totalCount ?? '—'} tickets</span></div>{tickets.isPending ? <p className="p-4 text-sm text-[#71817a]">Loading tickets…</p> : tickets.isError ? <div className="p-4"><p role="alert" className="text-sm text-red-700">Could not load support tickets: {getErrorMessage(tickets.error)}</p><button type="button" onClick={() => void tickets.refetch()} className="text-xs font-bold text-[#176f70]">Try again</button></div> : !tickets.data.items.length ? <div className="px-5 py-12 text-center"><LifeBuoy className="mx-auto text-[#8da19b]" size={25} /><p className="mb-0 mt-3 text-sm font-semibold">No tickets in this view</p></div> : <div className="divide-y divide-[#edf1ee]">{tickets.data.items.map((ticket) => <button key={ticket.ticketId} type="button" onClick={() => setSelectedId(ticket.ticketId)} className={`w-full px-4 py-3 text-left hover:bg-[#f8faf8] ${selectedId === ticket.ticketId ? 'bg-[#edf7f5]' : ''}`}><span className="flex items-center justify-between gap-2"><strong className="text-xs">Booking {ticket.bookingId.slice(0, 8).toUpperCase()}</strong><span className={`rounded-full px-2 py-1 text-[10px] font-bold ${statusTone(ticket.status)}`}>{ticket.status === 'InProgress' ? 'In progress' : ticket.status}</span></span><span className="mt-1 block truncate text-xs text-[#596b65]">{ticket.messages.at(-1)?.content || 'No messages'}</span><span className="mt-1 block text-[10px] text-[#899691]">Updated {dateTime(ticket.updatedAt)}</span></button>)}</div>}{!tickets.isPending && !tickets.isError && totalPages > 1 && <div className="flex items-center justify-between border-t border-[#e8eeea] px-3 py-2 text-xs text-[#71817a]"><span>Page {page} of {totalPages}</span><div className="flex gap-1"><button type="button" aria-label="Previous page" disabled={page <= 1} onClick={() => setPage((value) => value - 1)} className="grid size-8 place-items-center rounded border border-[#dce5df] disabled:opacity-40"><ChevronLeft size={15} /></button><button type="button" aria-label="Next page" disabled={page >= totalPages} onClick={() => setPage((value) => value + 1)} className="grid size-8 place-items-center rounded border border-[#dce5df] disabled:opacity-40"><ChevronRight size={15} /></button></div></div>}</section>

      <section className="overflow-hidden rounded-2xl border border-[#e3e9e9] bg-white">{!selectedId ? <div className="grid min-h-[420px] place-items-center p-8 text-center"><div><LifeBuoy className="mx-auto text-[#188b8d]" size={30} /><p className="mb-0 mt-3 text-sm font-bold text-[#263630]">Choose a ticket to review</p><p className="mb-0 mt-1 text-xs text-[#71817a]">Conversation and resolution tools appear here.</p></div></div> : selected.isPending ? <p className="p-5 text-sm text-[#71817a]">Loading ticket…</p> : selected.isError || !current ? <div className="p-5"><p role="alert" className="text-sm text-red-700">Could not load the ticket.</p><button type="button" onClick={() => void selected.refetch()} className="text-xs font-bold text-[#176f70]">Try again</button></div> : <><header className="flex flex-wrap items-center justify-between gap-3 border-b border-[#e8eeea] px-4 py-3"><div><h2 className="m-0 text-sm font-bold text-[#263630]">Booking {current.bookingId.slice(0, 8).toUpperCase()}</h2><p className="mb-0 mt-1 text-xs text-[#71817a]">Reported {dateTime(current.createdAt)}</p></div><span className={`rounded-full px-2.5 py-1 text-[10px] font-bold ${statusTone(current.status)}`}>{current.status === 'InProgress' ? 'In progress' : current.status}</span></header><div className="max-h-[45vh] min-h-48 space-y-3 overflow-y-auto p-4">{current.messages.map((message) => <article key={message.messageId} className={`max-w-[90%] rounded-xl p-3 ${message.senderId === user?.userId ? 'ml-auto bg-[#e5f3f1]' : 'bg-[#f4f7f5]'}`}><div className="flex justify-between gap-4"><strong className="text-[11px] text-[#52635a]">{message.senderId === user?.userId ? 'Admin' : 'Booking participant'}</strong><time className="text-[10px] text-[#83908a]">{dateTime(message.createdAt)}</time></div><p className="mb-0 mt-2 whitespace-pre-wrap text-sm text-[#263630]">{message.content}</p>{message.attachmentKey && <button type="button" onClick={() => void openEvidence(message.messageId)} className="mb-0 mt-2 block text-[10px] font-semibold text-[#176f70] underline">Open attached evidence</button>}</article>)}</div>

        {current.status !== 'Resolved' && <div className="space-y-3 border-t border-[#e8eeea] p-4"><div className="flex flex-wrap gap-2">{current.status === 'Open' && <button type="button" disabled={review.isPending} onClick={() => review.mutate()} className="inline-flex h-9 items-center gap-2 rounded-lg border border-[#dce5df] px-3 text-xs font-bold text-[#176f70] disabled:opacity-50"><Check size={14} />{review.isPending ? 'Taking…' : 'Take for review'}</button>}</div>{review.isError && <p role="alert" className="m-0 text-xs text-red-700">{getErrorMessage(review.error)}</p>}<form onSubmit={(event) => { event.preventDefault(); if (reply.trim()) send.mutate() }} className="flex gap-2"><div className="min-w-0 flex-1"><textarea value={reply} onChange={(event) => setReply(event.target.value)} maxLength={4000} rows={2} aria-label="Reply as admin" placeholder="Reply to the ticket…" className="min-h-10 w-full resize-y rounded-lg border border-[#dce5df] px-3 py-2 text-sm outline-none focus:border-[#78aaa0]" /><label className="mt-1 block text-[10px] text-[#71817a]">Attach evidence <input type="file" accept="image/jpeg,image/png,image/webp,application/pdf" onChange={(event) => setReplyFile(event.target.files?.[0] ?? null)} /></label>{replyFile && <span className="text-[10px] text-[#71817a]">{replyFile.name}</span>}</div><button type="submit" disabled={!reply.trim() || send.isPending} aria-label="Send reply" className="grid size-10 shrink-0 place-items-center rounded-lg bg-[#176f70] text-white disabled:opacity-50"><Send size={15} /></button></form>{evidenceError && <p role="alert" className="m-0 text-xs text-red-700">Could not open evidence: {evidenceError}</p>}{send.isError && <p role="alert" className="m-0 text-xs text-red-700">{getErrorMessage(send.error)}</p>}

          <form onSubmit={(event) => { event.preventDefault(); if (resolutionNote.trim()) resolve.mutate() }} className="grid gap-2 rounded-xl border border-[#e3e9e9] bg-[#f8faf8] p-3 sm:grid-cols-[140px_1fr_auto]"><label className="text-[11px] font-bold text-[#52635a]">Deposit to customer (%)<input type="number" min="0" max="100" step="1" value={refundPercent} onChange={(event) => setRefundPercent(event.target.value)} className="mt-1 h-9 w-full rounded-lg border border-[#dce5df] bg-white px-2 text-sm" /></label><label className="text-[11px] font-bold text-[#52635a]">Resolution note<textarea value={resolutionNote} onChange={(event) => setResolutionNote(event.target.value)} maxLength={2000} rows={2} required placeholder="Explain the decision" className="mt-1 w-full resize-y rounded-lg border border-[#dce5df] bg-white px-3 py-2 text-sm font-normal" /></label><button type="submit" disabled={!resolutionNote.trim() || Number(refundPercent) < 0 || Number(refundPercent) > 100 || resolve.isPending} className="h-9 self-end rounded-lg bg-[#176f70] px-3 text-xs font-bold text-white disabled:opacity-50">{resolve.isPending ? 'Resolving…' : 'Resolve ticket'}</button></form>{resolve.isError && <p role="alert" className="m-0 text-xs text-red-700">{getErrorMessage(resolve.error)}</p>}</div>}{current.status === 'Resolved' && <div className="border-t border-emerald-100 bg-emerald-50/50 p-4 text-sm"><strong className="text-emerald-900">Resolved · {current.depositToCustomerPercent}% to customer</strong>{current.resolutionNote && <p className="mb-0 mt-1 whitespace-pre-wrap text-xs text-emerald-900/80">{current.resolutionNote}</p>}</div>}</>}</section>
    </div>
  </div>
}
