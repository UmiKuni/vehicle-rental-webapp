import { CalendarDays, Minus, Plus } from 'lucide-react'
import type { ReactNode } from 'react'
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
  onStartDateTimeChange: (value: string) => void
  onRentalDurationChange: (value: number) => void
  onSeeCalendar: () => void
  availabilityFeedback: ReactNode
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
  onStartDateTimeChange,
  onRentalDurationChange,
  onSeeCalendar,
  availabilityFeedback,
}: BookingDatesDeliveryProps) {
  return (
    <div className="space-y-3">
      <label className="block text-[11px] font-semibold text-muted-foreground">
        Pick-up date and time (Vietnam time)
        <NativeDateTimeInput label="Pick-up date and time, Vietnam time" type="datetime-local" value={startDateTime} min={minStartDateTime} max={maxStartDateTime} required onChange={onStartDateTimeChange} className="mt-1 bg-muted/40" />
      </label>
      {availabilityFeedback}
      <button type="button" onClick={onSeeCalendar} className="inline-flex min-h-9 items-center gap-2 text-xs font-semibold text-[#1a8a9d] underline-offset-2 hover:underline">
        <CalendarDays size={16} aria-hidden="true" /> See scheduled calendar
      </button>
      <div className="flex items-center justify-between gap-3">
        <span id="booking-rental-duration-label" className="text-xs font-semibold text-foreground">{durationUnit === 'days' ? 'Rental days' : 'Rental hours'}</span>
        <div className="w-[154px] shrink-0" role="group" aria-labelledby="booking-rental-duration-label">
          {durationUnit ? <div className="flex h-11 items-center justify-between rounded-xl border border-border bg-muted/40 px-1">
            <button type="button" aria-label={`Decrease rental ${durationUnit}`} disabled={rentalDuration <= minDuration} onClick={() => onRentalDurationChange(rentalDuration - 1)} className="grid size-9 place-items-center rounded-lg disabled:opacity-40"><Minus size={17} /></button>
            <output aria-live="polite" className="text-sm font-semibold text-foreground">{rentalDuration} {durationUnit === 'days' ? 'd' : 'h'}</output>
            <button type="button" aria-label={`Increase rental ${durationUnit}`} disabled={rentalDuration >= maxDuration} onClick={() => onRentalDurationChange(rentalDuration + 1)} className="grid size-9 place-items-center rounded-lg disabled:opacity-40"><Plus size={17} /></button>
          </div> : <div className="flex h-11 items-center rounded-xl border border-border bg-muted/40 px-3 text-xs text-muted-foreground">{rentalOptionsError ? 'Rental options unavailable' : 'Loading rental options…'}</div>}
        </div>
      </div>
    </div>
  )
}
