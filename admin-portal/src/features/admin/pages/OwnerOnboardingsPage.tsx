import { useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { Building2, Check, ChevronLeft, ChevronRight, ExternalLink, FileText, RefreshCw, ShieldCheck, X } from 'lucide-react'
import { toast } from 'sonner'
import apiClient from '@/shared/lib/axios'
import { resolvePrivateStorageUrl } from '@/shared/lib/storage-url'
import { Button } from '@/shared/components/ui/Button'

interface OwnerDocument {
  storageKey: string
  accessUrl: string
}

interface PendingOwnerOnboarding {
  userId: string
  email: string
  phone: string
  fullName: string
  taxCode: string
  approvalStatus: string
  documents: OwnerDocument[]
}

interface PendingOwnerPage {
  items: PendingOwnerOnboarding[]
  totalCount: number
  page: number
  pageSize: number
  totalPages: number
}

export default function OwnerOnboardingsPage() {
  const queryClient = useQueryClient()
  const [page, setPage] = useState(1)
  const [rejecting, setRejecting] = useState<PendingOwnerOnboarding | null>(null)
  const [reason, setReason] = useState('')

  const applications = useQuery({
    queryKey: ['admin', 'owner-onboardings', page],
    queryFn: async () =>
      (await apiClient.get<PendingOwnerPage>('/users/owner-onboarding/pending', { params: { page, pageSize: 20 } })).data,
    staleTime: 0,
  })

  const review = useMutation({
    mutationFn: async ({ userId, approved, rejectReason }: { userId: string; approved: boolean; rejectReason?: string }) =>
      apiClient.put(`/users/${userId}/owner-onboarding/review`, { approved, rejectReason }),
    onSuccess: async (_data, variables) => {
      toast.success(variables.approved ? 'Owner application approved' : 'Owner application rejected')
      setRejecting(null)
      setReason('')
      await Promise.all([
        queryClient.invalidateQueries({ queryKey: ['admin', 'owner-onboardings'] }),
        queryClient.invalidateQueries({ queryKey: ['admin', 'users'] }),
      ])
    },
    onError: () => toast.error('Could not review this owner application. Refresh and try again.'),
  })

  const items = applications.data?.items ?? []
  const totalPages = Math.max(1, applications.data?.totalPages ?? 1)

  return (
    <div className="space-y-5">
      <div className="flex flex-col justify-between gap-4 sm:flex-row sm:items-end">
        <div>
          <p className="mb-1.5 text-[10px] font-extrabold tracking-[.14em] text-[#178b8d]">OWNER ONBOARDING</p>
          <h1 className="m-0 text-[27px] font-extrabold leading-tight tracking-[-.04em] text-[#172725] sm:text-[30px]">Pending owner requests</h1>
          <p className="mb-0 mt-1.5 text-sm font-medium text-[#65746d]">Review customer tax codes and business documents to grant Owner access.</p>
        </div>
        <Button variant="outline" size="sm" onClick={() => void applications.refetch()} loading={applications.isFetching}>
          <RefreshCw size={15} /> Refresh
        </Button>
      </div>

      {applications.isError ? (
        <section className="rounded-2xl border border-rose-200 bg-white p-8 text-center">
          <p className="font-bold text-[#263630]">Could not load pending owner requests</p>
          <p className="mt-1 text-sm text-[#68776d]">Check the users API connection and your admin access.</p>
          <Button className="mt-4" variant="outline" onClick={() => void applications.refetch()}>Try again</Button>
        </section>
      ) : applications.isPending ? (
        <div className="grid gap-4 lg:grid-cols-2">{[0, 1].map((item) => <div key={item} className="h-72 animate-pulse rounded-2xl bg-white" />)}</div>
      ) : items.length === 0 ? (
        <section className="rounded-2xl border border-[#e3e9e9] bg-white px-5 py-14 text-center">
          <span className="mx-auto grid size-12 place-items-center rounded-xl bg-[#eef5ef] text-[#39734f]"><ShieldCheck size={22} /></span>
          <h2 className="mb-0 mt-4 text-base font-bold text-[#20312c]">No pending owner requests</h2>
          <p className="mb-0 mt-1 text-sm text-[#6f7d74]">All owner onboarding applications have been reviewed.</p>
        </section>
      ) : (
        <>
          <div className="grid gap-4 xl:grid-cols-2">
            {items.map((item) => (
              <article key={item.userId} className="flex flex-col overflow-hidden rounded-2xl border border-[#e3e9e9] bg-white shadow-[0_3px_14px_#18312b08]">
                <div className="flex items-start justify-between gap-3 border-b border-[#e8eeea] px-5 py-4">
                  <div className="flex min-w-0 items-start gap-3">
                    <span className="grid size-10 shrink-0 place-items-center rounded-lg bg-[#e6f3f2] text-[#176f70]"><Building2 size={18} /></span>
                    <div className="min-w-0">
                      <h2 className="m-0 truncate text-sm font-bold text-[#20312c]">{item.fullName || 'Name not provided'}</h2>
                      <p className="mb-0 mt-1 truncate text-xs text-[#718078]">{item.email} · {item.phone || 'No phone'}</p>
                    </div>
                  </div>
                  <span className="shrink-0 rounded-md bg-amber-50 px-2.5 py-1 font-mono text-xs font-bold text-amber-900">Tax: {item.taxCode}</span>
                </div>

                <div className="flex-1 space-y-3 bg-[#f6f8f6] p-4">
                  <p className="m-0 text-xs font-bold uppercase tracking-wider text-[#65746d]">Business documents ({item.documents.length})</p>
                  {item.documents.length === 0 ? (
                    <p className="m-0 rounded-lg border border-dashed border-[#d7e1dc] bg-white p-4 text-xs text-[#718078]">No business documents attached.</p>
                  ) : (
                    <div className="grid gap-3 sm:grid-cols-2">
                      {item.documents.map((doc, index) => {
                        const url = resolvePrivateStorageUrl(doc.accessUrl)
                        const isPdf = doc.storageKey.toLowerCase().endsWith('.pdf')
                        return (
                          <a key={doc.storageKey} href={url} target="_blank" rel="noreferrer" className="group overflow-hidden rounded-xl border border-[#dce6e1] bg-white transition hover:border-[#178b8d]">
                            {isPdf ? (
                              <div className="flex h-36 flex-col items-center justify-center gap-2 bg-[#f3f8f7] p-3 text-center">
                                <FileText size={26} className="text-[#176f70]" />
                                <span className="text-xs font-bold text-[#20312c]">Document {index + 1} (PDF)</span>
                              </div>
                            ) : (
                              <img src={url} alt={`Business document ${index + 1} for ${item.fullName || item.email}`} className="h-36 w-full object-cover" />
                            )}
                            <div className="flex items-center justify-between border-t border-[#e8eeea] px-3 py-2 text-xs font-semibold text-[#176f70]">
                              <span>Open document {index + 1}</span>
                              <ExternalLink size={13} />
                            </div>
                          </a>
                        )
                      })}
                    </div>
                  )}
                </div>

                <div className="flex flex-col gap-3 border-t border-[#e8eeea] px-5 py-4 sm:flex-row sm:items-center sm:justify-between">
                  <span className="min-w-0 truncate font-mono text-[10px] text-[#829087]" title={item.userId}>User {item.userId}</span>
                  <div className="flex justify-end gap-2">
                    <Button size="sm" variant="outline" disabled={review.isPending} onClick={() => { setRejecting(item); setReason('') }}><X size={14} /> Reject</Button>
                    <Button size="sm" disabled={review.isPending} loading={review.isPending && review.variables?.userId === item.userId && review.variables?.approved} onClick={() => review.mutate({ userId: item.userId, approved: true })}><Check size={14} /> Approve</Button>
                  </div>
                </div>
              </article>
            ))}
          </div>

          {totalPages > 1 && (
            <div className="flex items-center justify-between rounded-2xl border border-[#e3e9e9] bg-white px-4 py-3">
              <span className="text-xs text-[#65746d]">Page {page} of {totalPages} · {applications.data?.totalCount ?? 0} pending</span>
              <div className="flex gap-2">
                <Button size="sm" variant="outline" disabled={page <= 1} onClick={() => setPage((p) => Math.max(1, p - 1))} aria-label="Previous page"><ChevronLeft size={16} /></Button>
                <Button size="sm" variant="outline" disabled={page >= totalPages} onClick={() => setPage((p) => Math.min(totalPages, p + 1))} aria-label="Next page"><ChevronRight size={16} /></Button>
              </div>
            </div>
          )}
        </>
      )}

      {rejecting && (
        <div className="fixed inset-0 z-50 grid place-items-center bg-black/35 p-4" onMouseDown={(event) => { if (event.target === event.currentTarget && !review.isPending) setRejecting(null) }}>
          <section role="dialog" aria-modal="true" aria-labelledby="reject-owner-title" className="w-full max-w-md rounded-2xl bg-white p-6 shadow-2xl">
            <p className="mb-2 text-[10px] font-bold tracking-[.14em] text-[#849087]">OWNER ONBOARDING</p>
            <h2 id="reject-owner-title" className="m-0 text-xl font-bold text-[#20312c]">Reject owner request?</h2>
            <p className="mt-2 text-sm text-[#64736f]">Tell {rejecting.fullName || rejecting.email} what needs to be updated before resubmitting.</p>
            <label className="mt-5 block text-xs font-semibold text-[#344239]">Reason
              <textarea value={reason} onChange={(event) => setReason(event.target.value)} maxLength={500} rows={3} className="mt-2 block w-full rounded-lg border border-[#dfe6e0] p-3 text-sm outline-none focus:border-[#7ca58a]" />
            </label>
            <div className="mt-5 flex justify-end gap-2">
              <Button variant="outline" disabled={review.isPending} onClick={() => setRejecting(null)}>Cancel</Button>
              <Button variant="destructive" disabled={!reason.trim() || review.isPending} loading={review.isPending} onClick={() => review.mutate({ userId: rejecting.userId, approved: false, rejectReason: reason.trim() })}>Reject request</Button>
            </div>
          </section>
        </div>
      )}
    </div>
  )
}
