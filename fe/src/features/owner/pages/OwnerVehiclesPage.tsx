import { useState } from 'react'
import { isAxiosError } from 'axios'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { CalendarDays, Camera, CarFront, Eye, EyeOff, Pencil, Plus, Settings2, Star, Trash2 } from 'lucide-react'
import { toast } from 'sonner'
import { useAuth } from '@/shared/contexts/AuthContext'
import { getErrorMessage } from '@/shared/lib/query-client'
import { ownerApi } from '../api/owner.api'
import type { OwnerPricingInput, OwnerPricingPlan, OwnerVehicle } from '../api/owner.api'
import type { VehicleType } from '@/types/vehicle.types'
import { Status } from './OwnerDashboardPage'
import { reviewApi } from '@/features/vehicles/api/review.api'
import { NativeDateTimeInput } from '@/shared/components/ui/NativeDateTimeInput'

const money = (value: number) => new Intl.NumberFormat('vi-VN').format(value)
const maxVehicleImageSize = 10 * 1024 * 1024
const supportedVehicleImageTypes = new Set(['image/jpeg', 'image/jpg', 'image/png', 'image/webp'])
type PricingFormState = Record<'weekdayRate' | 'weekendRate' | 'hourlyRate' | 'depositAmount' | 'kmLimit' | 'overKmFee' | 'cleaningFee', string>
const emptyPricing: PricingFormState = { weekdayRate: '', weekendRate: '', hourlyRate: '', depositAmount: '', kmLimit: '300', overKmFee: '', cleaningFee: '' }
const pricingFromPlan = (plan: OwnerPricingPlan): PricingFormState => ({
  weekdayRate: String(plan.weekdayRate.amount),
  weekendRate: String(plan.weekendRate.amount),
  hourlyRate: plan.hourlyRate ? String(plan.hourlyRate.amount) : '',
  depositAmount: String(plan.depositAmount.amount),
  kmLimit: String(plan.kmLimit),
  overKmFee: String(plan.feeRules.find((rule) => rule.type.toLowerCase() === 'overkm')?.amount.amount ?? ''),
  cleaningFee: String(plan.feeRules.find((rule) => rule.type.toLowerCase() === 'cleaning')?.amount.amount ?? ''),
})
const isValidPricing = (values: PricingFormState) => {
  const positive = (value: string) => value !== '' && Number.isSafeInteger(Number(value)) && Number(value) > 0
  const nonNegative = (value: string) => value !== '' && Number.isSafeInteger(Number(value)) && Number(value) >= 0
  const optionalNonNegative = (value: string) => value === '' || nonNegative(value)
  return positive(values.weekdayRate) && positive(values.weekendRate) && positive(values.kmLimit)
    && nonNegative(values.depositAmount) && (values.hourlyRate === '' || positive(values.hourlyRate))
    && optionalNonNegative(values.overKmFee) && optionalNonNegative(values.cleaningFee)
}
const pricingPayload = (values: PricingFormState): OwnerPricingInput => ({
  weekdayRate: Number(values.weekdayRate), weekendRate: Number(values.weekendRate),
  hourlyRate: values.hourlyRate === '' ? null : Number(values.hourlyRate),
  depositAmount: Number(values.depositAmount), kmLimit: Number(values.kmLimit),
  overKmFee: values.overKmFee === '' ? null : Number(values.overKmFee),
  cleaningFee: values.cleaningFee === '' ? null : Number(values.cleaningFee),
})

function PricingFields({ values, onChange }: { values: PricingFormState; onChange: (field: keyof PricingFormState, value: string) => void }) {
  const field = (key: keyof PricingFormState, label: string, required: boolean, min: number) => <Field label={label}>
    <input required={required} type="number" inputMode="numeric" min={min} step={1} value={values[key]} onChange={(event) => onChange(key, event.target.value)} className={inputClass} />
  </Field>
  return <>
    <div className="grid grid-cols-2 gap-3">
      {field('weekdayRate', 'Weekday rate (VND/day)', true, 1)}
      {field('weekendRate', 'Weekend rate (VND/day)', true, 1)}
      {field('hourlyRate', 'Hourly rate (VND/hour, optional)', false, 1)}
      {field('depositAmount', 'Security deposit (VND)', true, 0)}
      {field('kmLimit', 'Included km/day', true, 1)}
      {field('overKmFee', 'Over-km fee (VND/km, optional)', false, 0)}
      {field('cleaningFee', 'Cleaning fee (VND, optional)', false, 0)}
    </div>
    <p className="m-0 text-xs leading-5 text-[#71817a]">For rentals under 24 hours, the backend charges the lower of the hourly and daily prices. Leave hourly blank for daily-only rentals. The deposit can be 0.</p>
  </>
}

export default function OwnerVehiclesPage() {
  const { user } = useAuth()
  const queryClient = useQueryClient()
  const [showCreate, setShowCreate] = useState(false)
  const [vehicleToEdit, setVehicleToEdit] = useState<OwnerVehicle | null>(null)
  const [vehicleForPhotos, setVehicleForPhotos] = useState<OwnerVehicle | null>(null)
  const [vehicleForReviews, setVehicleForReviews] = useState<OwnerVehicle | null>(null)
  const [vehicleToComplete, setVehicleToComplete] = useState<OwnerVehicle | null>(null)
  const [vehicleForPricing, setVehicleForPricing] = useState<OwnerVehicle | null>(null)
  const [vehicleCalendar, setVehicleCalendar] = useState<OwnerVehicle | null>(null)
  const [adminHiddenIds, setAdminHiddenIds] = useState<string[]>([])
  const vehicles = useQuery({ queryKey: ['owner', 'vehicles', user?.id], queryFn: () => ownerApi.getVehicles(String(user!.id)), enabled: !!user?.id })
  const visibility = useMutation({
    mutationFn: ({ id, visible }: { id: string; visible: boolean }) => ownerApi.setVehicleVisibility(id, visible),
    onSuccess: async () => { toast.success('Vehicle listing updated.'); await queryClient.invalidateQueries({ queryKey: ['owner', 'vehicles'] }) },
    onError: (error, { id }) => {
      const code = isAxiosError(error) ? (error.response?.data as { errorCode?: string } | undefined)?.errorCode : undefined
      if (code === 'fleet.hidden_by_admin') {
        setAdminHiddenIds((ids) => ids.includes(id) ? ids : [...ids, id])
        toast.error('An admin hid this listing. Resubmit it for approval to publish it again.')
      } else toast.error(getErrorMessage(error))
    },
  })
  const resubmit = useMutation({
    mutationFn: (vehicleId: string) => ownerApi.submitVehicle(vehicleId),
    onSuccess: async (_, vehicleId) => {
      setAdminHiddenIds((ids) => ids.filter((id) => id !== vehicleId))
      toast.success('Listing sent for admin review.')
      await queryClient.invalidateQueries({ queryKey: ['owner', 'vehicles'] })
    },
    onError: (error) => toast.error(getErrorMessage(error)),
  })

  return <div className="space-y-5">
    <div className="flex flex-wrap items-end justify-between gap-3"><div><p className="mb-1 text-xs font-bold uppercase tracking-[.16em] text-[#218276]">OWNER FLEET</p><h2 className="m-0 text-2xl font-extrabold tracking-tight">My vehicles</h2></div><button type="button" onClick={() => setShowCreate(true)} className="inline-flex h-10 items-center gap-2 rounded-lg bg-[#20786d] px-4 text-sm font-bold text-white hover:bg-[#185f56]"><Plus size={16} /> Add vehicle</button></div>
    {vehicles.isPending ? <div className="rounded-2xl border border-[#e0e9e4] bg-white p-6 text-sm text-[#71817a]">Loading your fleet…</div> : vehicles.isError ? <div className="rounded-2xl border border-red-200 bg-red-50 p-5"><p role="alert" className="text-sm text-red-700">Could not load vehicles for this owner account.</p><button type="button" onClick={() => void vehicles.refetch()} className="mt-2 text-sm font-bold text-red-800">Retry</button></div> : vehicles.data.length === 0 ? <div className="rounded-2xl border border-dashed border-[#cbdad1] bg-white p-10 text-center"><CarFront className="mx-auto text-[#84a297]" size={28} /><h3 className="mb-0 mt-3 text-base font-bold">No vehicle listings yet</h3><p className="mb-4 mt-1 text-sm text-[#71817a]">Create a draft, set prices, upload at least three photos, then send it to the admin review queue.</p><button type="button" onClick={() => setShowCreate(true)} className="h-10 rounded-lg bg-[#20786d] px-4 text-sm font-bold text-white">Create your first listing</button></div> : <div className="grid gap-3 md:grid-cols-2">{vehicles.data.map((vehicle) => <VehicleCard key={vehicle.vehicleId} vehicle={vehicle} onEdit={() => setVehicleToEdit(vehicle)} onPhotos={() => setVehicleForPhotos(vehicle)} onReviews={() => setVehicleForReviews(vehicle)} onConfigure={() => setVehicleToComplete(vehicle)} onPricing={() => setVehicleForPricing(vehicle)} onCalendar={() => setVehicleCalendar(vehicle)} onVisibility={(visible) => visibility.mutate({ id: vehicle.vehicleId, visible })} onResubmit={() => resubmit.mutate(vehicle.vehicleId)} adminHidden={adminHiddenIds.includes(vehicle.vehicleId)} busy={visibility.isPending || resubmit.isPending} />)}</div>}

    {vehicleToEdit && <EditVehicleDialog vehicle={vehicleToEdit} onClose={() => setVehicleToEdit(null)} />}
    {vehicleForPhotos && <VehiclePhotosDialog vehicle={vehicleForPhotos} onClose={() => setVehicleForPhotos(null)} />}
    {vehicleForReviews && <OwnerVehicleReviewsDialog vehicle={vehicleForReviews} onClose={() => setVehicleForReviews(null)} />}
    {showCreate && <CreateVehicleDialog ownerId={String(user?.id ?? '')} onClose={() => setShowCreate(false)} onCreated={(vehicle) => { void queryClient.invalidateQueries({ queryKey: ['owner', 'vehicles'] }); setShowCreate(false); setVehicleToComplete(vehicle) }} />}
    {vehicleToComplete && <CompleteListingDialog vehicle={vehicleToComplete} onClose={() => setVehicleToComplete(null)} />}
    {vehicleForPricing && <VehiclePricingDialog vehicle={vehicleForPricing} onClose={() => setVehicleForPricing(null)} />}
    {vehicleCalendar && <OwnerAvailabilityDialog vehicle={vehicleCalendar} onClose={() => setVehicleCalendar(null)} />}
  </div>
}

function VehicleCard({ vehicle, onEdit, onPhotos, onReviews, onConfigure, onPricing, onCalendar, onVisibility, onResubmit, adminHidden, busy }: { vehicle: OwnerVehicle; onEdit: () => void; onPhotos: () => void; onReviews: () => void; onConfigure: () => void; onPricing: () => void; onCalendar: () => void; onVisibility: (visible: boolean) => void; onResubmit: () => void; adminHidden: boolean; busy: boolean }) {
  const status = vehicle.status.toUpperCase()
  const [failedCoverUrl, setFailedCoverUrl] = useState<string | null>(null)
  const hasCover = Boolean(vehicle.primaryImageUrl && failedCoverUrl !== vehicle.primaryImageUrl)
  return <article className="relative isolate overflow-hidden rounded-2xl border border-[#e0e9e4] bg-white shadow-sm">
    {hasCover && <><img src={vehicle.primaryImageUrl!} alt="" className="absolute inset-0 z-0 h-full w-full object-cover" loading="lazy" onError={() => setFailedCoverUrl(vehicle.primaryImageUrl ?? null)} /><div className="absolute inset-0 z-0 bg-gradient-to-b from-[#102f2a]/85 via-white/90 to-white" /></>}
    <div className="relative z-10 p-4 sm:p-5">
    <div className={`flex items-start justify-between gap-3 ${hasCover ? 'min-h-20' : ''}`}><div className="min-w-0"><p className={`m-0 truncate text-base font-extrabold ${hasCover ? 'text-white' : ''}`}>{vehicle.brandName} {vehicle.modelName}</p><p className={`mb-0 mt-1 text-xs font-semibold ${hasCover ? 'text-white/85' : 'text-[#70817a]'}`}>{vehicle.plateNumber} · {vehicle.seats} seats · {vehicle.transmission}</p></div><Status status={vehicle.status} /></div>
    <p className="mb-0 mt-3 truncate text-xs text-[#70817a]">{vehicle.address}</p>
    <div className="mt-4 flex flex-wrap gap-2 border-t border-[#edf1ee] pt-3">
      {(status === 'DRAFT' || status === 'HIDDEN') && <button type="button" onClick={onEdit} className="inline-flex h-9 items-center gap-1.5 rounded-lg border border-[#dce7e1] px-3 text-xs font-bold text-[#49635c]"><Pencil size={14} /> Edit details</button>}
      <button type="button" onClick={onPhotos} className="inline-flex h-9 items-center gap-1.5 rounded-lg border border-[#dce7e1] px-3 text-xs font-bold text-[#49635c]"><Camera size={14} /> {(status === 'DRAFT' || status === 'HIDDEN') ? 'Manage photos' : 'View photos'}</button>
      <button type="button" onClick={onReviews} className="inline-flex h-9 items-center gap-1.5 rounded-lg border border-[#dce7e1] px-3 text-xs font-bold text-[#49635c]"><Star size={14} /> Reviews</button>
      {status === 'DRAFT' && <button type="button" onClick={onConfigure} className="inline-flex h-9 items-center gap-1.5 rounded-lg bg-[#20786d] px-3 text-xs font-bold text-white"><Settings2 size={14} /> Complete listing</button>}
      <button type="button" onClick={onPricing} className="inline-flex h-9 items-center gap-1.5 rounded-lg border border-[#dce7e1] px-3 text-xs font-bold text-[#49635c]"><Settings2 size={14} /> Pricing</button>
      {(status === 'PUBLISHED' || status === 'HIDDEN') && <button type="button" onClick={onCalendar} className="inline-flex h-9 items-center gap-1.5 rounded-lg border border-[#dce7e1] px-3 text-xs font-bold text-[#49635c]"><CalendarDays size={14} /> Availability</button>}
      {status === 'PUBLISHED' && <button type="button" disabled={busy} onClick={() => onVisibility(false)} className="inline-flex h-9 items-center gap-1.5 rounded-lg border border-[#dce7e1] px-3 text-xs font-bold text-[#49635c] disabled:opacity-50"><EyeOff size={14} /> Hide listing</button>}
      {status === 'HIDDEN' && (adminHidden
        ? <button type="button" disabled={busy} onClick={onResubmit} className="inline-flex h-9 items-center gap-1.5 rounded-lg border border-[#dce7e1] px-3 text-xs font-bold text-[#49635c] disabled:opacity-50"><Settings2 size={14} /> Resubmit for review</button>
        : <button type="button" disabled={busy} onClick={() => onVisibility(true)} className="inline-flex h-9 items-center gap-1.5 rounded-lg border border-[#dce7e1] px-3 text-xs font-bold text-[#49635c] disabled:opacity-50"><Eye size={14} /> Show listing</button>)}
      {status === 'PENDINGAPPROVAL' && <span className="self-center text-xs text-[#71817a]">Waiting for admin review. Details and photos are read-only.</span>}
    </div>
    </div>
  </article>
}

function OwnerAvailabilityDialog({ vehicle, onClose }: { vehicle: OwnerVehicle; onClose: () => void }) {
  const queryClient = useQueryClient()
  const now = new Date()
  const from = new Date(now.getFullYear(), now.getMonth(), 1).toISOString()
  const to = new Date(now.getFullYear(), now.getMonth() + 4, 0, 23, 59, 59).toISOString()
  const [startTime, setStartTime] = useState('')
  const [endTime, setEndTime] = useState('')
  const [reason, setReason] = useState('')
  const [type, setType] = useState<'OwnerBlocked' | 'Maintenance'>('OwnerBlocked')
  const key = ['owner', 'calendar', vehicle.vehicleId, from, to] as const
  const calendar = useQuery({ queryKey: key, queryFn: () => ownerApi.getCalendar(vehicle.vehicleId, from, to) })
  const block = useMutation({
    mutationFn: () => ownerApi.blockSchedule(vehicle.vehicleId, { startTime: new Date(startTime).toISOString(), endTime: new Date(endTime).toISOString(), reason: reason.trim(), type }),
    onSuccess: async () => { toast.success('Vehicle availability was blocked.'); setStartTime(''); setEndTime(''); setReason(''); await queryClient.invalidateQueries({ queryKey: key }) },
    onError: (error) => toast.error(getErrorMessage(error)),
  })
  const unblock = useMutation({
    mutationFn: ownerApi.unblockSchedule,
    onSuccess: async () => { toast.success('Schedule block removed.'); await queryClient.invalidateQueries({ queryKey: key }) },
    onError: (error) => toast.error(getErrorMessage(error)),
  })
  const valid = !!startTime && !!endTime && Number.isFinite(new Date(startTime).getTime()) && Number.isFinite(new Date(endTime).getTime()) && new Date(endTime) > new Date(startTime) && new Date(endTime) > new Date()

  return <Dialog title="Manage vehicle availability" onClose={() => block.isPending || unblock.isPending ? undefined : onClose()}>
    <p className="-mt-2 text-xs text-[#71817a]">{vehicle.brandName} {vehicle.modelName} · {vehicle.plateNumber}. Booking and hold periods are shown with owner blocks.</p>
    <form onSubmit={(event) => { event.preventDefault(); if (valid && !block.isPending) block.mutate() }} className="grid gap-3 rounded-xl bg-[#f6f9f7] p-3 sm:grid-cols-2">
      <Field label="Block starts"><NativeDateTimeInput required label="Block starts" type="datetime-local" value={startTime} onChange={setStartTime} className="bg-white" /></Field>
      <Field label="Block ends"><NativeDateTimeInput required label="Block ends" type="datetime-local" value={endTime} onChange={setEndTime} className="bg-white" /></Field>
      <Field label="Reason"><input value={reason} onChange={(event) => setReason(event.target.value)} maxLength={500} className={inputClass} placeholder="Personal use or scheduled service" /></Field>
      <Field label="Type"><select value={type} onChange={(event) => setType(event.target.value as 'OwnerBlocked' | 'Maintenance')} className={inputClass}><option value="OwnerBlocked">Personal use</option><option value="Maintenance">Maintenance</option></select></Field>
      <button type="submit" disabled={!valid || block.isPending || unblock.isPending} className="h-10 rounded-lg bg-[#20786d] px-4 text-xs font-bold text-white disabled:opacity-50 sm:col-span-2">{block.isPending ? 'Saving block…' : 'Block selected dates'}</button>
    </form>
    <div className="mt-4">
      <div className="flex items-center justify-between"><h4 className="m-0 text-sm font-bold">Next four months</h4>{calendar.isError && <button type="button" onClick={() => void calendar.refetch()} className="text-xs font-bold text-red-700">Retry</button>}</div>
      {calendar.isPending ? <p className="py-5 text-xs text-[#71817a]">Loading schedule…</p> : calendar.isError ? <p role="alert" className="py-4 text-xs text-red-700">Could not load the vehicle schedule.</p> : (calendar.data ?? []).length === 0 ? <p className="py-5 text-xs text-[#71817a]">No scheduled bookings or blocks in this period.</p> : <div className="mt-2 max-h-64 divide-y divide-[#edf1ee] overflow-y-auto">{[...(calendar.data ?? [])].sort((a, b) => a.startTime.localeCompare(b.startTime)).map((entry) => {
        const removable = ['OwnerBlocked', 'Maintenance'].includes(entry.type)
        return <div key={entry.id} className="flex flex-wrap items-center justify-between gap-2 py-3 text-xs"><div><p className="m-0 font-bold text-[#354743]">{entry.type === 'OwnerBlocked' ? 'Personal use' : entry.type === 'Maintenance' ? 'Maintenance' : entry.type}</p><p className="mb-0 mt-1 text-[#71817a]">{new Date(entry.startTime).toLocaleString()} – {new Date(entry.endTime).toLocaleString()}</p>{entry.note && <p className="mb-0 mt-1 text-[#71817a]">{entry.note}</p>}</div>{removable && <button type="button" disabled={unblock.isPending || block.isPending} onClick={() => unblock.mutate(entry.id)} className="rounded-md border border-[#dce7e1] px-2.5 py-1.5 text-[10px] font-bold text-[#49635c] disabled:opacity-50">Remove block</button>}</div>
      })}</div>}
    </div>
    <div className="mt-4 flex justify-end"><button type="button" disabled={block.isPending || unblock.isPending} onClick={onClose} className="h-10 rounded-lg border border-[#dce7e1] px-4 text-sm font-semibold">Close</button></div>
  </Dialog>
}

function EditVehicleDialog({ vehicle, onClose }: { vehicle: OwnerVehicle; onClose: () => void }) {
  const queryClient = useQueryClient()
  const [error, setError] = useState('')
  const [vehicleType, setVehicleType] = useState<VehicleType>(vehicle.vehicleType)
  const [brandId, setBrandId] = useState(vehicle.brandId)
  const [modelId, setModelId] = useState(vehicle.modelId)
  const [transmission, setTransmission] = useState<'Auto' | 'Manual'>(vehicle.transmission === 'Manual' ? 'Manual' : 'Auto')
  const [seats, setSeats] = useState(String(vehicle.seats))
  const [latitude, setLatitude] = useState(String(vehicle.location?.latitude ?? ''))
  const [longitude, setLongitude] = useState(String(vehicle.location?.longitude ?? ''))
  const [address, setAddress] = useState(vehicle.address)
  const brands = useQuery({ queryKey: ['owner', 'fleet-brands', vehicleType], queryFn: () => ownerApi.getBrands(vehicleType) })
  const models = useQuery({ queryKey: ['owner', 'fleet-models', brandId, vehicleType], queryFn: () => ownerApi.getModels(brandId, vehicleType), enabled: !!brandId })
  const update = useMutation({
    mutationFn: () => ownerApi.updateVehicle(vehicle.vehicleId, {
      brandId,
      modelId,
      vehicleType,
      transmission,
      seats: Number(seats),
      latitude: Number(latitude),
      longitude: Number(longitude),
      address: address.trim(),
    }),
    onSuccess: async () => {
      toast.success('Vehicle details updated.')
      await queryClient.invalidateQueries({ queryKey: ['owner', 'vehicles'] })
      onClose()
    },
    onError: (requestError) => setError(getErrorMessage(requestError)),
  })
  const minSeats = vehicleType === 'Motorbike' ? 1 : 2
  const maxSeats = vehicleType === 'Motorbike' ? 2 : 16
  const valid = !!brandId && !!modelId && !!address.trim() && Number.isInteger(Number(seats)) && Number(seats) >= minSeats && Number(seats) <= maxSeats && latitude !== '' && longitude !== '' && Number.isFinite(Number(latitude)) && Number.isFinite(Number(longitude)) && Number(latitude) >= -90 && Number(latitude) <= 90 && Number(longitude) >= -180 && Number(longitude) <= 180

  return <Dialog title="Edit vehicle details" onClose={update.isPending ? () => undefined : onClose}>
    <p className="-mt-2 mb-4 text-xs leading-5 text-[#71817a]">Update the vehicle information used in its listing. License plate numbers can’t be changed here.</p>
    {(brands.isError || models.isError) && <p role="alert" className="text-xs text-red-700">Could not load the vehicle catalog. <button type="button" onClick={() => { void brands.refetch(); void models.refetch() }} className="underline">Retry</button></p>}
    <form onSubmit={(event) => { event.preventDefault(); if (valid && !update.isPending) update.mutate() }} className="grid gap-3 sm:grid-cols-2">
      <Field label="Vehicle type"><select value={vehicleType} onChange={(event) => { const nextType = event.target.value as VehicleType; setVehicleType(nextType); setBrandId(''); setModelId(''); setSeats(nextType === 'Motorbike' ? '2' : '5') }} className={inputClass}><option value="Car">Car</option><option value="Motorbike">Motorbike</option></select></Field>
      <Field label="Brand"><select required value={brandId} onChange={(event) => { setBrandId(event.target.value); setModelId('') }} className={inputClass}><option value="">Select brand</option>{(brands.data ?? []).map((brand) => <option key={brand.brandId} value={brand.brandId}>{brand.name}</option>)}</select></Field>
      <Field label="Model"><select required value={modelId} onChange={(event) => setModelId(event.target.value)} disabled={!brandId || models.isPending} className={inputClass}><option value="">{models.isPending ? 'Loading…' : 'Select model'}</option>{(models.data ?? []).map((model) => <option key={model.modelId} value={model.modelId}>{model.name}</option>)}</select></Field>
      <Field label="Transmission"><select value={transmission} onChange={(event) => setTransmission(event.target.value as 'Auto' | 'Manual')} className={inputClass}><option value="Auto">Automatic</option><option value="Manual">Manual</option></select></Field>
      <Field label="Seats"><input required type="number" min={minSeats} max={maxSeats} value={seats} onChange={(event) => setSeats(event.target.value)} className={inputClass} /></Field>
      <Field label="Address"><input required value={address} onChange={(event) => setAddress(event.target.value)} maxLength={500} className={inputClass} /></Field>
      <Field label="Latitude"><input required type="number" min={-90} max={90} step="any" value={latitude} onChange={(event) => setLatitude(event.target.value)} className={inputClass} /></Field>
      <Field label="Longitude"><input required type="number" min={-180} max={180} step="any" value={longitude} onChange={(event) => setLongitude(event.target.value)} className={inputClass} /></Field>
      {error && <p role="alert" className="rounded-lg bg-red-50 p-3 text-xs text-red-800 sm:col-span-2">{error}</p>}
      <div className="flex justify-end gap-2 pt-2 sm:col-span-2"><button type="button" disabled={update.isPending} onClick={onClose} className="h-10 rounded-lg border border-[#dce7e1] px-4 text-sm font-semibold disabled:opacity-50">Cancel</button><button type="submit" disabled={!valid || update.isPending || brands.isPending || models.isPending} className="h-10 rounded-lg bg-[#20786d] px-4 text-sm font-bold text-white disabled:opacity-50">{update.isPending ? 'Saving…' : 'Save changes'}</button></div>
    </form>
  </Dialog>
}

function OwnerVehicleReviewsDialog({ vehicle, onClose }: { vehicle: OwnerVehicle; onClose: () => void }) {
  const summary = useQuery({
    queryKey: ['vehicle-rating-summary', vehicle.vehicleId],
    queryFn: () => reviewApi.getVehicleRatingSummary(vehicle.vehicleId),
  })
  const reviews = useQuery({
    queryKey: ['owner', 'vehicle-reviews', vehicle.vehicleId],
    queryFn: () => reviewApi.getVehicleReviews(vehicle.vehicleId, 1, 20),
  })

  return <Dialog title={`Reviews · ${vehicle.brandName} ${vehicle.modelName}`} onClose={onClose}>
    <div className="mb-4 flex items-center gap-2 rounded-xl bg-[#f2f7f3] p-3 text-sm">
      <Star size={17} fill="currentColor" className="text-amber-500" />
      <strong>{summary.data?.averageRating ? summary.data.averageRating.toFixed(1) : '—'}</strong>
      <span className="text-[#71817a]">· {summary.data?.totalReviews ?? 0} reviews</span>
    </div>
    {reviews.isPending ? <p className="py-5 text-xs text-[#71817a]">Loading reviews…</p> : reviews.isError ? <div className="py-4 text-xs text-red-700"><p role="alert">Could not load reviews.</p><button type="button" onClick={() => void reviews.refetch()} className="underline">Retry</button></div> : reviews.data.items.length === 0 ? <p className="py-5 text-xs text-[#71817a]">No reviews yet.</p> : <div className="max-h-[55dvh] divide-y divide-[#edf1ee] overflow-y-auto">{reviews.data.items.map((review) => <article key={review.id} className="py-3"><div className="flex items-center justify-between gap-3 text-xs"><strong>{review.reviewerName}</strong><span className="inline-flex items-center gap-1 font-bold"><Star size={13} fill="currentColor" className="text-amber-500" />{review.rating.toFixed(1)}</span></div><time dateTime={review.createdAt} className="mt-1 block text-[10px] text-[#829088]">{new Intl.DateTimeFormat('vi-VN', { dateStyle: 'medium' }).format(new Date(review.createdAt))}</time><p className="mb-0 mt-2 whitespace-pre-wrap text-xs leading-5 text-[#52655d]">{review.comment}</p></article>)}</div>}
    {reviews.data && reviews.data.totalPages > 1 && <p className="mb-0 mt-3 text-[10px] text-[#71817a]">Showing the latest 20 of {reviews.data.totalCount} reviews.</p>}
  </Dialog>
}

function CreateVehicleDialog({ ownerId, onClose, onCreated }: { ownerId: string; onClose: () => void; onCreated: (vehicle: OwnerVehicle) => void }) {
  const [vehicleType, setVehicleType] = useState<VehicleType>('Car')
  const [brandId, setBrandId] = useState('')
  const [modelId, setModelId] = useState('')
  const [plateNumber, setPlateNumber] = useState('')
  const [transmission, setTransmission] = useState<'Auto' | 'Manual'>('Auto')
  const [seats, setSeats] = useState(5)
  const [latitude, setLatitude] = useState('')
  const [longitude, setLongitude] = useState('')
  const [address, setAddress] = useState('')
  const brands = useQuery({ queryKey: ['owner', 'fleet-brands', vehicleType], queryFn: () => ownerApi.getBrands(vehicleType) })
  const models = useQuery({ queryKey: ['owner', 'fleet-models', brandId, vehicleType], queryFn: () => ownerApi.getModels(brandId, vehicleType), enabled: !!brandId })
  const create = useMutation({
    mutationFn: () => ownerApi.createVehicle({ ownerId, plateNumber: plateNumber.trim(), brandId, modelId, vehicleType, transmission, seats, latitude: Number(latitude), longitude: Number(longitude), address: address.trim() }),
    onSuccess: (vehicle) => onCreated(vehicle),
    onError: (error) => toast.error(getErrorMessage(error)),
  })
  const minSeats = vehicleType === 'Motorbike' ? 1 : 2
  const maxSeats = vehicleType === 'Motorbike' ? 2 : 16
  const valid = !!ownerId && !!brandId && !!modelId && !!plateNumber.trim() && !!address.trim() && Number.isInteger(seats) && seats >= minSeats && seats <= maxSeats && latitude !== '' && longitude !== '' && Number.isFinite(Number(latitude)) && Number.isFinite(Number(longitude)) && Number(latitude) >= -90 && Number(latitude) <= 90 && Number(longitude) >= -180 && Number(longitude) <= 180

  return <Dialog title="Create vehicle draft" onClose={onClose}>
    <p className="-mt-2 text-xs leading-5 text-[#71817a]">The backend creates the vehicle as Draft. You’ll configure the rental prices and upload at least three photos in the next step before submitting it for review.</p>
    {brands.isError && <p role="alert" className="text-xs text-red-700">Could not load vehicle brands. <button type="button" onClick={() => void brands.refetch()} className="underline">Retry</button></p>}
    <form onSubmit={(event) => { event.preventDefault(); if (valid) create.mutate() }} className="grid gap-3 sm:grid-cols-2">
      <Field label="Vehicle type"><select value={vehicleType} onChange={(event) => { const nextType = event.target.value as VehicleType; setVehicleType(nextType); setBrandId(''); setModelId(''); setSeats(nextType === 'Motorbike' ? 2 : 5) }} className={inputClass}><option value="Car">Car</option><option value="Motorbike">Motorbike</option></select></Field>
      <Field label="Brand"><select required value={brandId} onChange={(event) => { setBrandId(event.target.value); setModelId('') }} className={inputClass}><option value="">Select brand</option>{(brands.data ?? []).map((brand) => <option key={brand.brandId} value={brand.brandId}>{brand.name}</option>)}</select></Field>
      <Field label="Model"><select required value={modelId} onChange={(event) => setModelId(event.target.value)} disabled={!brandId || models.isPending} className={inputClass}><option value="">{models.isPending ? 'Loading…' : 'Select model'}</option>{(models.data ?? []).map((model) => <option key={model.modelId} value={model.modelId}>{model.name}</option>)}</select></Field>
      <Field label="License plate"><input required value={plateNumber} onChange={(event) => setPlateNumber(event.target.value.toUpperCase())} maxLength={15} className={inputClass} placeholder="51A-123.45" /></Field>
      <Field label="Transmission"><select value={transmission} onChange={(event) => setTransmission(event.target.value as 'Auto' | 'Manual')} className={inputClass}><option value="Auto">Automatic</option><option value="Manual">Manual</option></select></Field>
      <Field label="Seats"><input required type="number" min={minSeats} max={maxSeats} value={seats} onChange={(event) => setSeats(Number(event.target.value))} className={inputClass} /></Field>
      <Field label="Address"><input required value={address} onChange={(event) => setAddress(event.target.value)} maxLength={500} className={inputClass} /></Field>
      <Field label="Latitude"><input required type="number" min={-90} max={90} step="any" value={latitude} onChange={(event) => setLatitude(event.target.value)} className={inputClass} placeholder="10.78" /></Field>
      <Field label="Longitude"><input required type="number" min={-180} max={180} step="any" value={longitude} onChange={(event) => setLongitude(event.target.value)} className={inputClass} placeholder="106.70" /></Field>
      <div className="flex justify-end gap-2 pt-2 sm:col-span-2"><button type="button" onClick={onClose} className="h-10 rounded-lg border border-[#dce7e1] px-4 text-sm font-semibold">Cancel</button><button type="submit" disabled={!valid || create.isPending || brands.isPending || models.isPending} className="h-10 rounded-lg bg-[#20786d] px-4 text-sm font-bold text-white disabled:opacity-50">{create.isPending ? 'Creating…' : 'Create draft'}</button></div>
    </form>
  </Dialog>
}

function VehiclePhotosDialog({ vehicle, onClose }: { vehicle: OwnerVehicle; onClose: () => void }) {
  const queryClient = useQueryClient()
  const [files, setFiles] = useState<File[]>([])
  const [uploading, setUploading] = useState(false)
  const [uploadError, setUploadError] = useState('')
  const [photoActionError, setPhotoActionError] = useState('')
  const [confirmRemoveId, setConfirmRemoveId] = useState<string | null>(null)
  const key = ['owner', 'vehicle-images', vehicle.vehicleId] as const
  const images = useQuery({ queryKey: key, queryFn: () => ownerApi.getVehicleImages(vehicle.vehicleId) })
  const refresh = async () => {
    await Promise.all([
      queryClient.invalidateQueries({ queryKey: key }),
      queryClient.invalidateQueries({ queryKey: ['owner', 'vehicles'] }),
    ])
  }
  const primary = useMutation({
    mutationFn: (imageId: string) => ownerApi.setPrimaryVehicleImage(vehicle.vehicleId, imageId),
    onSuccess: async () => { setPhotoActionError(''); toast.success('Cover photo updated.'); await refresh() },
    onError: (requestError) => setPhotoActionError(getErrorMessage(requestError)),
  })
  const remove = useMutation({
    mutationFn: (imageId: string) => ownerApi.removeVehicleImage(vehicle.vehicleId, imageId),
    onSuccess: async () => { setPhotoActionError(''); setConfirmRemoveId(null); toast.success('Photo removed.'); await refresh() },
    onError: (requestError) => setPhotoActionError(getErrorMessage(requestError)),
  })
  const busy = uploading || primary.isPending || remove.isPending
  const status = vehicle.status.toUpperCase()
  const canEdit = status === 'DRAFT' || status === 'HIDDEN'
  const invalidFiles = files.some((file) => !supportedVehicleImageTypes.has(file.type.toLowerCase()) || file.size > maxVehicleImageSize)
  const canRemove = canEdit && (status === 'DRAFT' || (images.data?.length ?? 0) > 3)

  const upload = async () => {
    if (!canEdit || busy || files.length === 0 || invalidFiles) return
    setUploading(true)
    setUploadError('')
    try {
      for (const file of files) {
        await ownerApi.uploadVehicleImage(vehicle.vehicleId, file)
        setFiles((current) => current.filter((selected) => selected !== file))
        await refresh()
      }
      toast.success('Photos added to your vehicle.')
    } catch (error) {
      setUploadError(`${getErrorMessage(error)} Retry to upload the remaining photos.`)
    } finally {
      setUploading(false)
    }
  }

  return <Dialog title={canEdit ? 'Manage vehicle photos' : 'Vehicle photos'} onClose={() => { if (!busy) onClose() }}>
    <p className="-mt-2 text-xs text-[#71817a]">{vehicle.brandName} {vehicle.modelName} · {vehicle.plateNumber}</p>
    {!canEdit && <p className="mt-3 rounded-lg bg-[#f2f7f3] p-3 text-xs text-[#52655d]">Photos are read-only while this listing is {status === 'PUBLISHED' ? 'published' : 'under review'}.</p>}
    {photoActionError && <p role="alert" className="mt-3 rounded-lg bg-red-50 p-3 text-xs text-red-800">{photoActionError}</p>}
    {images.isPending ? <p className="py-8 text-center text-sm text-[#71817a]">Loading photos…</p> : images.isError ? <div role="alert" className="rounded-lg bg-red-50 p-3 text-sm text-red-700">Could not load photos. <button type="button" onClick={() => void images.refetch()} className="font-bold underline">Retry</button></div> : images.data.length === 0 ? <p className="rounded-xl border border-dashed border-[#cbdad1] p-6 text-center text-sm text-[#71817a]">No photos yet. Add at least three before submitting this listing.</p> : <div className="grid grid-cols-2 gap-3 sm:grid-cols-3">{images.data.map((image) => <div key={image.imageId} className="overflow-hidden rounded-xl border border-[#dce7e1] bg-[#f6f9f7]">
      <img src={image.url} alt={`${vehicle.brandName} ${vehicle.modelName} vehicle photo`} className="aspect-[4/3] w-full object-cover" loading="lazy" />
      <div className="flex min-h-10 items-center justify-between gap-1 p-2">
        {image.isPrimary ? <span className="text-[11px] font-bold text-[#20786d]">Cover photo</span> : canEdit ? <button type="button" disabled={busy} onClick={() => primary.mutate(image.imageId)} className="text-[11px] font-bold text-[#20786d] underline disabled:opacity-50">Set as cover</button> : null}
        {canEdit && <button type="button" aria-label="Remove photo" title={canRemove ? 'Remove photo' : 'Keep at least three photos'} disabled={busy || !canRemove} onClick={() => setConfirmRemoveId(image.imageId)} className="rounded-md p-1.5 text-red-700 hover:bg-red-50 disabled:opacity-40"><Trash2 size={15} /></button>}
      </div>
      {confirmRemoveId === image.imageId && <div className="flex items-center justify-between gap-2 border-t border-[#dce7e1] bg-white p-2 text-[11px]"><span>Remove this photo?</span><div className="flex gap-2"><button type="button" disabled={busy} onClick={() => setConfirmRemoveId(null)} className="font-semibold">Cancel</button><button type="button" disabled={busy} onClick={() => remove.mutate(image.imageId)} className="font-bold text-red-700">Remove</button></div></div>}
    </div>)}</div>}
    {canEdit && !canRemove && !images.isPending && !images.isError && <p className="mb-0 mt-3 text-xs text-[#71817a]">Submitted listings need at least three photos. Add a replacement before removing one.</p>}
    {canEdit && <div className="mt-5 border-t border-[#edf1ee] pt-4">
      <label className="block text-xs font-semibold text-[#52655d]">Add photos (JPG, PNG or WEBP; 10 MB maximum each)<input type="file" accept="image/jpeg,image/jpg,image/png,image/webp" multiple disabled={busy} onChange={(event) => { setFiles(Array.from(event.target.files ?? [])); event.target.value = ''; setUploadError('') }} className="mt-2 block w-full rounded-lg border border-[#dce7e1] bg-white p-2 text-xs disabled:opacity-50" /></label>
      {invalidFiles && <p role="alert" className="mt-2 text-xs text-red-700">Choose JPG, PNG or WEBP files smaller than 10 MB each.</p>}
      {uploadError && <p role="alert" className="mt-2 text-xs text-red-700">{uploadError}</p>}
      <div className="mt-4 flex justify-end gap-2"><button type="button" disabled={busy} onClick={onClose} className="h-10 rounded-lg border border-[#dce7e1] px-4 text-sm font-semibold disabled:opacity-50">Close</button><button type="button" disabled={busy || files.length === 0 || invalidFiles} onClick={() => void upload()} className="h-10 rounded-lg bg-[#20786d] px-4 text-sm font-bold text-white disabled:opacity-50">{uploading ? 'Uploading…' : `Add ${files.length || ''} photo${files.length === 1 ? '' : 's'}`}</button></div>
    </div>}
    {!canEdit && <div className="mt-5 flex justify-end"><button type="button" onClick={onClose} className="h-10 rounded-lg border border-[#dce7e1] px-4 text-sm font-semibold">Close</button></div>}
  </Dialog>
}

function VehiclePricingDialog({ vehicle, onClose }: { vehicle: OwnerVehicle; onClose: () => void }) {
  const plan = useQuery({ queryKey: ['owner', 'vehicle-pricing', vehicle.vehicleId], queryFn: () => ownerApi.getVehiclePricing(vehicle.vehicleId), retry: false })
  const pricingNotFound = isAxiosError(plan.error) && plan.error.response?.status === 404
  return <Dialog title={pricingNotFound ? 'Set vehicle pricing' : 'Edit vehicle pricing'} onClose={onClose}>
    <p className="-mt-2 mb-4 text-xs text-[#71817a]">{vehicle.brandName} {vehicle.modelName} · {vehicle.plateNumber}. Price changes apply to new bookings; existing bookings keep their saved price.</p>
    {plan.isPending ? <p className="text-sm text-[#71817a]">Loading current pricing…</p>
      : plan.isError && !pricingNotFound ? <p role="alert" className="text-sm text-red-700">Could not load the current pricing. <button type="button" onClick={() => void plan.refetch()} className="font-semibold underline">Retry</button></p>
        : <VehiclePricingEditor key={vehicle.vehicleId} vehicleId={vehicle.vehicleId} ownerId={vehicle.ownerId} initial={plan.data ? pricingFromPlan(plan.data) : emptyPricing} onClose={onClose} />}
  </Dialog>
}

function VehiclePricingEditor({ vehicleId, ownerId, initial, onClose }: { vehicleId: string; ownerId: string; initial: PricingFormState; onClose: () => void }) {
  const queryClient = useQueryClient()
  const [values, setValues] = useState(initial)
  const [error, setError] = useState('')
  const save = useMutation({
    mutationFn: () => ownerApi.configurePricing(vehicleId, ownerId, pricingPayload(values)),
    onSuccess: async () => {
      toast.success('Vehicle pricing updated. New bookings will use these rates.')
      await Promise.all([
        queryClient.invalidateQueries({ queryKey: ['owner', 'vehicle-pricing', vehicleId] }),
        queryClient.invalidateQueries({ queryKey: ['vehicle-pricing-plan', vehicleId] }),
        queryClient.invalidateQueries({ queryKey: ['vehicle-pricing-quote', vehicleId] }),
        queryClient.invalidateQueries({ queryKey: ['owner', 'vehicles'] }),
      ])
      onClose()
    },
    onError: (requestError) => setError(getErrorMessage(requestError)),
  })
  return <form onSubmit={(event) => { event.preventDefault(); if (isValidPricing(values) && !save.isPending) save.mutate() }} className="space-y-4">
    <PricingFields values={values} onChange={(field, value) => { setValues((current) => ({ ...current, [field]: value })); setError('') }} />
    {error && <p role="alert" className="rounded-lg bg-red-50 p-3 text-xs text-red-800">{error}</p>}
    <div className="flex justify-end gap-2"><button type="button" disabled={save.isPending} onClick={onClose} className="h-10 rounded-lg border border-[#dce7e1] px-4 text-sm font-semibold">Cancel</button><button type="submit" disabled={!isValidPricing(values) || save.isPending} className="h-10 rounded-lg bg-[#20786d] px-4 text-sm font-bold text-white disabled:opacity-50">{save.isPending ? 'Saving…' : 'Save pricing'}</button></div>
  </form>
}

function CompleteListingDialog({ vehicle, onClose }: { vehicle: OwnerVehicle; onClose: () => void }) {
  const queryClient = useQueryClient()
  const images = useQuery({ queryKey: ['owner', 'vehicle-images', vehicle.vehicleId], queryFn: () => ownerApi.getVehicleImages(vehicle.vehicleId) })
  const existingPlan = useQuery({ queryKey: ['owner', 'vehicle-pricing', vehicle.vehicleId], queryFn: () => ownerApi.getVehiclePricing(vehicle.vehicleId), retry: false })
  const [editedPricing, setEditedPricing] = useState<PricingFormState>(emptyPricing)
  const [pricingTouched, setPricingTouched] = useState(false)
  const [files, setFiles] = useState<File[]>([])
  const [pricesSaved, setPricesSaved] = useState(false)
  const [uploadedCount, setUploadedCount] = useState(0)
  const [error, setError] = useState('')
  const [pending, setPending] = useState(false)
  const invalidFiles = files.some((file) => !supportedVehicleImageTypes.has(file.type.toLowerCase()) || file.size > maxVehicleImageSize)
  const pricing = pricingTouched ? editedPricing : existingPlan.data ? pricingFromPlan(existingPlan.data) : emptyPricing
  const pricingNotFound = isAxiosError(existingPlan.error) && existingPlan.error.response?.status === 404
  const canContinue = isValidPricing(pricing) && !!images.data && images.data.length + files.length >= 3 && !invalidFiles && (existingPlan.isSuccess || pricingNotFound)

  const finish = async (event: React.FormEvent) => {
    event.preventDefault()
    if (!canContinue || pending) return
    setPending(true)
    setError('')
    try {
      if (!pricesSaved) {
        await ownerApi.configurePricing(vehicle.vehicleId, vehicle.ownerId, pricingPayload(pricing))
        setPricesSaved(true)
        await queryClient.invalidateQueries({ queryKey: ['vehicle-pricing-plan', vehicle.vehicleId] })
      }
      for (let index = uploadedCount; index < files.length; index += 1) {
        await ownerApi.uploadVehicleImage(vehicle.vehicleId, files[index])
        setUploadedCount(index + 1)
      }
      await ownerApi.submitVehicle(vehicle.vehicleId)
      toast.success('Listing submitted for admin review.')
      await queryClient.invalidateQueries({ queryKey: ['owner', 'vehicles'] })
      onClose()
    } catch (requestError) {
      const code = isAxiosError(requestError) ? (requestError.response?.data as { errorCode?: string } | undefined)?.errorCode : undefined
      const message = code === 'pricing.concurrent_modification'
        ? 'The pricing changed at the same time in another session. Review the current rates and try saving again.'
        : getErrorMessage(requestError)
      setError(`${message} The vehicle remains a draft; retry here after correcting the issue.`)
      await queryClient.invalidateQueries({ queryKey: ['owner', 'vehicles'] })
    } finally {
      setPending(false)
    }
  }

  return <Dialog title="Complete vehicle listing" onClose={pending ? () => undefined : onClose}>
    <p className="-mt-2 text-xs text-[#71817a]">{vehicle.brandName} {vehicle.modelName} · {vehicle.plateNumber}. Set the rates and ensure at least three photos are saved. Manage the cover photo from your fleet card.</p>
    <form onSubmit={(event) => void finish(event)} className="space-y-4">
      {existingPlan.isPending ? <p className="text-xs text-[#71817a]">Checking saved pricing…</p> : existingPlan.isError && !pricingNotFound ? <p role="alert" className="text-xs text-red-700">Could not load saved pricing. <button type="button" onClick={() => void existingPlan.refetch()} className="underline">Retry</button></p> : null}
      <PricingFields values={pricing} onChange={(field, value) => { setEditedPricing({ ...pricing, [field]: value }); setPricingTouched(true); setPricesSaved(false) }} />
      <label className="block text-xs font-semibold text-[#52655d]">Add vehicle photos (JPG, PNG or WEBP up to 10 MB each)<input type="file" accept="image/jpeg,image/jpg,image/png,image/webp" multiple disabled={pending || uploadedCount > 0} onChange={(event) => { setFiles(Array.from(event.target.files ?? [])) }} className="mt-1.5 block w-full rounded-lg border border-[#dce7e1] bg-white p-2 text-xs disabled:opacity-50" /></label>
      {images.isPending ? <p className="-mt-3 text-xs text-[#71817a]">Checking saved photos…</p> : images.isError ? <p role="alert" className="-mt-3 text-xs text-red-700">Could not check saved photos. <button type="button" onClick={() => void images.refetch()} className="font-bold underline">Retry</button></p> : <p className="-mt-3 text-xs text-[#71817a]">{images.data.length} saved photo{images.data.length === 1 ? '' : 's'} · at least 3 needed to submit</p>}
      {files.length > 0 && <p className="-mt-3 text-[11px] text-[#71817a]">{files.length} selected · {uploadedCount} uploaded</p>}
      {invalidFiles && <p role="alert" className="-mt-3 text-xs text-red-700">Use JPG, PNG or WEBP images. Each file must be no larger than 10 MB.</p>}
      {error && <p role="alert" className="rounded-lg bg-red-50 p-3 text-xs text-red-800">{error}</p>}
      <div className="flex justify-end gap-2"><button type="button" disabled={pending} onClick={onClose} className="h-10 rounded-lg border border-[#dce7e1] px-4 text-sm font-semibold disabled:opacity-50">Close</button><button type="submit" disabled={!canContinue || pending} className="h-10 rounded-lg bg-[#20786d] px-4 text-sm font-bold text-white disabled:opacity-50">{pending ? 'Saving listing…' : 'Submit for review'}</button></div>
      {pricesSaved && <p className="m-0 text-[10px] text-[#71817a]">Configured weekday {money(Number(pricing.weekdayRate))} ₫, weekend {money(Number(pricing.weekendRate))} ₫, deposit {money(Number(pricing.depositAmount))} ₫.</p>}
    </form>
  </Dialog>
}

const inputClass = 'h-10 w-full rounded-lg border border-[#dce7e1] bg-white px-3 text-sm outline-none focus:border-[#73a99a]'
function Field({ label, children }: { label: string; children: React.ReactNode }) { return <label className="block text-xs font-semibold text-[#52655d]">{label}<span className="mt-1.5 block">{children}</span></label> }
function Dialog({ title, onClose, children }: { title: string; onClose: () => void; children: React.ReactNode }) { return <div className="fixed inset-0 z-50 grid place-items-center bg-black/45 p-4" role="presentation" onMouseDown={(event) => { if (event.target === event.currentTarget) onClose() }}><section role="dialog" aria-modal="true" aria-labelledby="owner-dialog-title" className="max-h-[92dvh] w-full max-w-2xl overflow-y-auto rounded-2xl bg-white p-5 shadow-2xl sm:p-6"><h3 id="owner-dialog-title" className="mb-4 mt-0 text-xl font-extrabold">{title}</h3>{children}</section></div> }
