import { MapPin, Minus, Plus } from 'lucide-react'
import { NativeDateTimeInput } from '@/shared/components/ui/NativeDateTimeInput'

interface BookingDatesDeliveryProps {
  startDateTime: string
  minStartDateTime: string
  maxStartDateTime: string
  durationUnit: 'hours' | 'days' | null
  rentalOptionsError: boolean
  rentalDuration: number
  minDuration: number
  maxDuration: number
  returnDateTime: string
  pickupLocation: string
  onStartDateTimeChange: (value: string) => void
  onRentalDurationChange: (value: number) => void
}

export function BookingDatesDelivery({
  startDateTime,
  minStartDateTime,
  maxStartDateTime,
  durationUnit,
  rentalOptionsError,
  rentalDuration,
  minDuration,
  maxDuration,
  returnDateTime,
  pickupLocation,
  onStartDateTimeChange,
  onRentalDurationChange,
}: BookingDatesDeliveryProps) {
  return (
    <>
      <div className="space-y-3">
        <label className="block text-[11px] font-semibold text-muted-foreground">
          Pick-up date and time (Vietnam time)
          <NativeDateTimeInput label="Pick-up date and time, Vietnam time" type="datetime-local" value={startDateTime} min={minStartDateTime} max={maxStartDateTime} required onChange={onStartDateTimeChange} className="mt-1 bg-muted/40" />
        </label>
        <div className="booking-date-grid grid grid-cols-2 gap-3">
          <div>
            <span className="block text-[11px] font-semibold text-muted-foreground">{durationUnit === 'days' ? 'Rental days' : 'Rental hours'}</span>
            {durationUnit ? <div className="mt-1 flex h-11 items-center justify-between rounded-xl border border-border bg-muted/40 px-1">
              <button type="button" aria-label={`Decrease rental ${durationUnit}`} disabled={rentalDuration <= minDuration} onClick={() => onRentalDurationChange(rentalDuration - 1)} className="grid size-9 place-items-center rounded-lg disabled:opacity-40"><Minus size={17} /></button>
              <output aria-live="polite" className="text-sm font-semibold text-foreground">{rentalDuration} {durationUnit === 'days' ? 'd' : 'h'}</output>
              <button type="button" aria-label={`Increase rental ${durationUnit}`} disabled={rentalDuration >= maxDuration} onClick={() => onRentalDurationChange(rentalDuration + 1)} className="grid size-9 place-items-center rounded-lg disabled:opacity-40"><Plus size={17} /></button>
            </div> : <div className="mt-1 flex h-11 items-center rounded-xl border border-border bg-muted/40 px-3 text-xs text-muted-foreground">{rentalOptionsError ? 'Rental options unavailable' : 'Loading rental options…'}</div>}
          </div>
          <div>
            <span className="block text-[11px] font-semibold text-muted-foreground">Return (Vietnam time)</span>
            <div className="mt-1 flex min-h-11 items-center rounded-xl border border-border bg-muted/40 px-3 text-xs font-medium text-foreground" aria-live="polite">{returnDateTime}</div>
          </div>
        </div>
      </div>
      <div className="text-[11px] text-muted-foreground">
        <span className="font-semibold">Pick-up station</span>
        <p className="mt-1 flex items-start gap-2 rounded-xl border border-border bg-muted/40 p-3 text-xs text-foreground"><MapPin size={16} className="mt-0.5 shrink-0" aria-hidden="true" />{pickupLocation || 'Station address unavailable'}</p>
        <p className="mt-1">Collect the vehicle at this address.</p>
      </div>
    </>
  )
}
