import { useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { ArrowDown, ArrowUp, Check, ChevronLeft, ChevronRight, Eye, EyeOff, RefreshCw, Search, X } from 'lucide-react'
import { toast } from 'sonner'
import apiClient from '@/shared/lib/axios'
import { Badge } from '@/shared/components/ui/Badge'
import { Button } from '@/shared/components/ui/Button'
import { ErrorState } from '@/shared/components/common/StateViews'

interface FleetVehicle {
  vehicleId: string
  plateNumber: string
  brandName: string
  modelName: string
  status: string
  transmission: string
  seats: number
  address: string
  primaryImageUrl?: string | null
  imageUrls: string[]
}
interface PendingVehiclesPage {
  items: FleetVehicle[]
  totalCount: number
  page: number
  pageSize: number
  totalPages: number
}
type ReviewAction = 'approve' | 'reject' | 'unpublish'
type VehicleTab = 'pending' | 'published'
type VehicleSort = 'plate' | 'vehicle' | 'address'
type SortDirection = 'asc' | 'desc'

const statusVariant = (status: string): 'success' | 'warning' | 'neutral' =>
  status === 'Published' ? 'success' : status === 'PendingApproval' ? 'warning' : 'neutral'

export default function AdminVehiclesPage() {
  const queryClient = useQueryClient()
  const [search, setSearch] = useState('')
  const [tab, setTab] = useState<VehicleTab>('pending')
  const [page, setPage] = useState(1)
  const [sortBy, setSortBy] = useState<VehicleSort>('plate')
  const [sortDirection, setSortDirection] = useState<SortDirection>('asc')
  const [selected, setSelected] = useState<FleetVehicle | null>(null)
  const [viewing, setViewing] = useState<FleetVehicle | null>(null)
  const [reason, setReason] = useState('')

  const pending = useQuery({
    queryKey: ['admin', 'fleet', 'pending', page, search, sortBy, sortDirection],
    queryFn: async () =>
      (await apiClient.get<PendingVehiclesPage>('/fleet/vehicles/pending', {
        params: { page, pageSize: 20, search: search.trim() || undefined, sortBy, sortDirection },
      })).data,
  })
  const published = useQuery({
    queryKey: ['admin', 'fleet', 'published'],
    queryFn: async () => (await apiClient.get<FleetVehicle[]>('/fleet/vehicles')).data,
  })
  const vehicles = tab === 'pending' ? pending : published
  const sourceRows = tab === 'pending' ? pending.data?.items ?? [] : published.data ?? []
  const rows = tab === 'pending' ? sourceRows : sourceRows
    .filter((vehicle) =>
      `${vehicle.plateNumber} ${vehicle.brandName} ${vehicle.modelName} ${vehicle.status} ${vehicle.transmission} ${vehicle.address}`
        .toLocaleLowerCase()
        .includes(search.trim().toLocaleLowerCase())
    )
    .sort((left, right) => {
      const leftValue = sortBy === 'plate' ? left.plateNumber : sortBy === 'address' ? left.address : `${left.brandName} ${left.modelName}`
      const rightValue = sortBy === 'plate' ? right.plateNumber : sortBy === 'address' ? right.address : `${right.brandName} ${right.modelName}`
      const result = leftValue.localeCompare(rightValue, undefined, { numeric: true, sensitivity: 'base' })
      return sortDirection === 'asc' ? result : -result
    })

  const mutation = useMutation({
    mutationFn: async ({ vehicle, action, note }: { vehicle: FleetVehicle; action: ReviewAction; note?: string }) => {
      const body = action === 'reject' || action === 'unpublish' ? { reason: note } : undefined
      await apiClient.post(`/fleet/vehicles/${vehicle.vehicleId}/${action}`, body)
    },
    onSuccess: async () => {
      toast.success('Vehicle status updated')
      setSelected(null)
      setReason('')
      if (tab === 'pending' && page > 1 && (pending.data?.items.length ?? 0) === 1) setPage((value) => Math.max(1, value - 1))
      await queryClient.invalidateQueries({ queryKey: ['admin', 'fleet'] })
    },
    onError: () => toast.error('Could not update this vehicle. Check your access and try again.'),
  })

  if (vehicles.isError)
    return (
      <ErrorState
        message={tab === 'pending' ? 'Could not load pending vehicle reviews.' : 'Could not load the published fleet.'}
        onRetry={() => void vehicles.refetch()}
      />
    )

  const count = tab === 'pending' ? pending.data?.totalCount : published.data?.length
  const totalPages = Math.max(1, pending.data?.totalPages ?? 1)

  return (
    <div className="admin-page space-y-4">
      <div className="flex flex-col justify-between gap-3 sm:flex-row sm:items-end">
        <div>
          <p className="mb-1.5 text-[10px] font-extrabold tracking-[.14em] text-[#178b8d]">FLEET OPERATIONS</p>
          <h1 className="m-0 text-[27px] font-extrabold leading-tight tracking-[-.04em] text-[#172725] sm:text-[30px]">Vehicle management</h1>
          <p className="mb-0 mt-1.5 text-[14px] font-semibold text-[#64736f]">Review listings and control what customers can book.</p>
        </div>
        <Button variant="outline" size="sm" onClick={() => void vehicles.refetch()} loading={vehicles.isFetching}>
          <RefreshCw size={15} /> Refresh
        </Button>
      </div>

      <section className="overflow-hidden rounded-2xl border border-[#e3e9e9] bg-white shadow-[0_3px_14px_#18312b08]">
        <div className="flex flex-col gap-3 border-b border-[#e8eeea] px-4 py-3.5 sm:px-5">
          <div className="flex flex-col gap-3 lg:flex-row lg:items-center lg:justify-between">
            <div className="flex shrink-0 gap-1 self-start rounded-lg bg-[#f2f6f4] p-1 lg:self-auto" role="tablist" aria-label="Vehicle status">
              <button type="button" role="tab" aria-selected={tab === 'pending'} onClick={() => { setTab('pending'); setSearch('') }} className={`rounded-md px-3 py-2 text-xs font-bold transition ${tab === 'pending' ? 'bg-white text-[#176f70] shadow-sm' : 'text-[#71817a] hover:text-[#263733]'}`}>
                Pending review{pending.data ? ` (${pending.data.totalCount})` : ''}
              </button>
              <button type="button" role="tab" aria-selected={tab === 'published'} onClick={() => { setTab('published'); setSearch('') }} className={`rounded-md px-3 py-2 text-xs font-bold transition ${tab === 'published' ? 'bg-white text-[#176f70] shadow-sm' : 'text-[#71817a] hover:text-[#263733]'}`}>
                Published{published.data ? ` (${published.data.length})` : ''}
              </button>
            </div>
            <div className="flex w-full flex-col gap-2.5 sm:flex-row sm:items-center lg:w-auto">
              <div className="admin-search w-full sm:flex-1 lg:w-72 xl:w-80">
                <Search size={15} aria-hidden="true" />
                <input aria-label={tab === 'pending' ? 'Search all pending vehicles' : 'Search published vehicles'} value={search} onChange={(event) => { setSearch(event.target.value); setPage(1) }} placeholder={tab === 'pending' ? 'Search plate, vehicle, address…' : 'Search published vehicles…'} className="admin-search-field text-sm font-medium text-[#263733] placeholder:font-normal" />
              </div>
              <div className="flex h-9 shrink-0 items-center justify-between gap-2 rounded-lg border border-[#dce5e2] bg-white px-2.5 text-xs font-semibold text-[#6f7d74] transition focus-within:border-[#bdc9c6] focus-within:shadow-[0_0_0_2px_rgb(104_122_117/12%)] sm:justify-start">
                <div className="flex items-center gap-1.5">
                  <span className="text-[#829087]">Sort</span>
                  <select aria-label="Sort vehicle listings" value={sortBy} onChange={(event) => { setSortBy(event.target.value as VehicleSort); setPage(1) }} className="min-h-0! cursor-pointer rounded-none! border-0! bg-transparent! p-0! pr-1! text-xs font-semibold text-[#263733] outline-none! focus:outline-none! focus-visible:outline-none!">
                    <option value="plate">Plate</option>
                    <option value="vehicle">Make and model</option>
                    <option value="address">Address</option>
                  </select>
                </div>
                <span className="h-4 w-px bg-[#e3e9e9]" aria-hidden="true" />
                <button type="button" aria-label={`Sort ${sortDirection === 'asc' ? 'descending' : 'ascending'}`} title={`Sort ${sortDirection === 'asc' ? 'descending' : 'ascending'}`} onClick={() => { setSortDirection((value) => value === 'asc' ? 'desc' : 'asc'); setPage(1) }} className="grid size-6 shrink-0 place-items-center rounded text-[#176f70] transition hover:bg-[#f2f6f4]">
                  {sortDirection === 'asc' ? <ArrowUp size={14} /> : <ArrowDown size={14} />}
                </button>
              </div>
            </div>
          </div>
          <div className="flex flex-wrap items-center justify-between gap-2 text-xs font-medium text-[#6f7d74]">
            <span>{tab === 'pending' ? 'Listings awaiting approval' : 'Vehicles currently available to customers'} · {count ?? '—'} total{tab === 'pending' && ' · Search and sort across all pending listings'}</span>
            {tab === 'pending' && totalPages > 1 && <span className="flex items-center gap-2">
              <button type="button" aria-label="Previous page" disabled={page <= 1 || pending.isFetching} onClick={() => setPage((value) => Math.max(1, value - 1))} className="grid size-7 place-items-center rounded border border-[#dce5df] disabled:opacity-40"><ChevronLeft size={15} /></button>
              Page {page} of {totalPages}
              <button type="button" aria-label="Next page" disabled={page >= totalPages || pending.isFetching} onClick={() => setPage((value) => Math.min(totalPages, value + 1))} className="grid size-7 place-items-center rounded border border-[#dce5df] disabled:opacity-40"><ChevronRight size={15} /></button>
            </span>}
          </div>
        </div>

        {vehicles.isPending ? <div className="space-y-2 p-4">{[0, 1, 2, 3].map((item) => <div key={item} className="h-12 animate-pulse rounded bg-[#f3f6f3]" />)}</div> : rows.length === 0 ? (
          <div className="px-5 py-12 text-center text-sm font-medium text-[#6f7d74]">
            {search ? 'No vehicles match this search.' : tab === 'pending' ? 'No vehicles are waiting for review.' : 'No published vehicles found.'}
          </div>
        ) : <div className="overflow-x-auto">
          <table className="w-full min-w-[780px] text-left text-sm">
            <thead className="bg-[#f7f9f7] text-xs font-bold uppercase tracking-[.08em] text-[#58675e]"><tr><th className="px-5 py-2.5">Vehicle</th><th className="px-4 py-2.5">Plate</th><th className="px-4 py-2.5">Status</th><th className="px-4 py-2.5">Seats</th><th className="px-5 py-2.5 text-right">Actions</th></tr></thead>
            <tbody>{rows.map((vehicle) => <tr key={vehicle.vehicleId} className="border-t border-[#e9eeea] text-[#263630] hover:bg-[#f8faf8]">
              <td className="px-5 py-3"><span className="flex items-center gap-3"><span className="size-12 shrink-0 overflow-hidden rounded-lg bg-[#edf6f4]">{vehicle.primaryImageUrl ? <img src={vehicle.primaryImageUrl} alt="" className="size-full object-cover" /> : <span className="grid size-full place-items-center text-[10px] text-[#71817a]">No photo</span>}</span><span><strong className="block text-[14px] font-bold tracking-[-.015em] text-[#1d2c27]">{vehicle.brandName} {vehicle.modelName}</strong><span className="mt-0.5 block text-[11px] font-medium text-[#68776d]">{vehicle.transmission} · {vehicle.address}</span></span></span></td>
              <td className="px-4 py-3 font-mono text-[13px] font-semibold tabular-nums text-[#43534a]">{vehicle.plateNumber}</td>
              <td className="px-4 py-3"><Badge variant={statusVariant(vehicle.status)} dot className="px-2 py-0.5 text-[11px] font-bold">{vehicle.status}</Badge></td>
              <td className="px-4 py-3 text-[13px] font-bold tabular-nums text-[#263630]">{vehicle.seats}</td>
              <td className="px-5 py-3"><div className="flex justify-end gap-1">
                {vehicle.status === 'PendingApproval' && <><button type="button" title="View all vehicle photos" onClick={() => setViewing(vehicle)} className="grid size-8 place-items-center rounded-md text-[#176f70] hover:bg-[#edf5ef]" aria-label={`View photos for ${vehicle.plateNumber}`}><Eye size={15} /></button><button type="button" title="Approve listing" onClick={() => mutation.mutate({ vehicle, action: 'approve' })} disabled={mutation.isPending} className="grid size-8 place-items-center rounded-md text-[#38734e] hover:bg-[#edf5ef] disabled:opacity-50"><Check size={16} /></button><button type="button" title="Reject listing" onClick={() => { setSelected(vehicle); setReason('') }} className="grid size-8 place-items-center rounded-md text-[#a44d43] hover:bg-[#fff0ee]"><X size={16} /></button></>}
                {vehicle.status === 'Published' && <button type="button" title="Unpublish listing" onClick={() => { setSelected(vehicle); setReason('') }} className="grid size-8 place-items-center rounded-md text-[#a44d43] hover:bg-[#fff0ee]"><EyeOff size={16} /></button>}
              </div></td>
            </tr>)}</tbody>
          </table>
        </div>}
      </section>

      {selected && <div className="fixed inset-0 z-50 grid place-items-center bg-white/20 p-4" role="presentation" onMouseDown={(event) => { if (event.target === event.currentTarget) setSelected(null) }}>
        <section role="dialog" aria-modal="true" aria-labelledby="vehicle-action-title" className="w-full max-w-lg rounded-2xl bg-white p-6 shadow-2xl">
          <p className="mb-2 text-[10px] font-bold tracking-[.14em] text-[#849087]">LISTING REVIEW</p>
          <h2 id="vehicle-action-title" className="m-0 text-xl font-semibold">{selected.status === 'Published' ? 'Unpublish this listing?' : 'Reject this listing?'}</h2>
          <p className="mt-2 text-sm text-[#7d8980]">{selected.brandName} {selected.modelName} · {selected.plateNumber}</p>
          <label className="mt-5 block text-xs font-semibold">Reason<textarea value={reason} onChange={(event) => setReason(event.target.value)} rows={3} maxLength={450} className="mt-2 block w-full rounded-lg border border-[#dfe6e0] p-3 text-sm outline-none focus:border-[#7ca58a]" placeholder="Explain why this listing is being changed" /></label>
          {mutation.isError && <p role="alert" className="mt-3 text-xs text-red-700">Could not complete this action. Please try again.</p>}
          <div className="mt-5 flex justify-end gap-2"><Button variant="outline" onClick={() => setSelected(null)}>Keep listing</Button><Button variant="destructive" disabled={!reason.trim() || mutation.isPending} loading={mutation.isPending} onClick={() => mutation.mutate({ vehicle: selected, action: selected.status === 'Published' ? 'unpublish' : 'reject', note: reason.trim() })}>Confirm</Button></div>
        </section>
      </div>}
      {viewing && <div className="fixed inset-0 z-50 grid place-items-center bg-[#14211dcc] p-4" role="presentation" onMouseDown={(event) => { if (event.target === event.currentTarget) setViewing(null) }}>
        <section role="dialog" aria-modal="true" aria-labelledby="vehicle-photos-title" className="max-h-[90vh] w-full max-w-3xl overflow-y-auto rounded-2xl bg-white p-5 shadow-2xl sm:p-6">
          <div className="flex items-start justify-between gap-4"><div><p className="mb-2 text-[10px] font-bold tracking-[.14em] text-[#849087]">PENDING VEHICLE PHOTOS</p><h2 id="vehicle-photos-title" className="m-0 text-xl font-semibold">{viewing.brandName} {viewing.modelName}</h2><p className="mb-0 mt-1 text-sm text-[#7d8980]">{viewing.plateNumber} · {viewing.imageUrls?.length ?? 0} photos</p></div><Button variant="outline" size="sm" onClick={() => setViewing(null)}>Close</Button></div>
          {viewing.imageUrls?.length ? <div className="mt-5 grid grid-cols-1 gap-3 sm:grid-cols-2">{viewing.imageUrls.map((url, index) => <figure key={`${url}-${index}`} className="m-0 overflow-hidden rounded-xl border border-[#e3e9e9] bg-[#f7f9f7]"><img src={url} alt={`${viewing.brandName} ${viewing.modelName} photo ${index + 1}`} className="aspect-[4/3] w-full object-contain" /><figcaption className="px-3 py-2 text-xs font-semibold text-[#58675e]">{index === 0 ? 'Primary photo' : `Photo ${index + 1}`}</figcaption></figure>)}</div> : <p className="mt-5 rounded-lg bg-[#f7f9f7] p-5 text-center text-sm text-[#68776d]">No vehicle photos were uploaded.</p>}
        </section>
      </div>}
    </div>
  )
}
