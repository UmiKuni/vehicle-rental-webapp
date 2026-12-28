import { useState } from 'react'
import { useQuery } from '@tanstack/react-query'
import apiClient from '@/shared/lib/axios'
import { Button } from '@/shared/components/ui/Button'
import { Dialog, DialogContent, DialogDescription, DialogTitle } from '@/shared/components/ui/Dialog'

interface CalendarEntry {
  id: string
  type: 'Booked' | 'Hold' | 'OwnerBlocked' | 'Maintenance'
  startTime: string
  endTime: string
}

interface BookingScheduleCalendarProps {
  vehicleId: string
  startDateTime: string
  minStartDateTime: string
  maxStartDateTime: string
  onSelectDate: (date: string) => void
  onClose: () => void
}

const weekDays = ['Sun', 'Mon', 'Tue', 'Wed', 'Thu', 'Fri', 'Sat']
const vietnamTime = new Intl.DateTimeFormat('en-GB', {
  timeZone: 'Asia/Ho_Chi_Minh', day: 'numeric', month: 'short',
  hour: '2-digit', minute: '2-digit', hour12: false,
})

function addDays(day: string, count: number) {
  const date = new Date(`${day}T00:00:00Z`)
  date.setUTCDate(date.getUTCDate() + count)
  return date.toISOString().slice(0, 10)
}

function displayDay(day: string, options: Intl.DateTimeFormatOptions) {
  return new Intl.DateTimeFormat('en-GB', { timeZone: 'UTC', ...options }).format(new Date(`${day}T12:00:00Z`))
}

function overlapsDay(entry: CalendarEntry, day: string) {
  const dayStart = new Date(`${day}T00:00:00+07:00`).getTime()
  const dayEnd = new Date(`${addDays(day, 1)}T00:00:00+07:00`).getTime()
  return new Date(entry.startTime).getTime() < dayEnd && new Date(entry.endTime).getTime() > dayStart
}

function entryLabel(type: CalendarEntry['type']) {
  if (type === 'Booked') return 'Reserved'
  if (type === 'Hold') return 'Temporarily held'
  if (type === 'Maintenance') return 'Maintenance'
  return 'Owner unavailable'
}

export function BookingScheduleCalendar({ vehicleId, startDateTime, minStartDateTime, maxStartDateTime, onSelectDate, onClose }: BookingScheduleCalendarProps) {
  const firstDay = minStartDateTime.slice(0, 10)
  const lastDay = maxStartDateTime.slice(0, 10)
  const [selectedDay, setSelectedDay] = useState(() => {
    const current = startDateTime.slice(0, 10)
    return current >= firstDay && current <= lastDay ? current : firstDay
  })
  const days: string[] = []
  for (let day = firstDay; day <= lastDay; day = addDays(day, 1)) days.push(day)
  const months = [...new Set(days.map((day) => day.slice(0, 7)))]
  const calendar = useQuery({
    queryKey: ['vehicle-schedule', vehicleId, firstDay, lastDay],
    queryFn: async () => {
      const { data } = await apiClient.get<CalendarEntry[]>(`/availability/vehicles/${vehicleId}/calendar`, {
        params: {
          from: new Date(`${firstDay}T00:00:00+07:00`).toISOString(),
          to: new Date(`${addDays(lastDay, 1)}T00:00:00+07:00`).toISOString(),
        },
      })
      return data
    },
    staleTime: 30_000,
  })
  const busyDays = calendar.data ?? []
  const selectedEntries = busyDays.filter((entry) => overlapsDay(entry, selectedDay))

  return (
    <Dialog open onOpenChange={(open) => { if (!open) onClose() }}>
      <DialogContent className="flex max-h-[88dvh] w-[calc(100%-24px)] max-w-md flex-col gap-0 overflow-hidden rounded-2xl bg-background p-0">
        <div className="shrink-0 border-b border-border px-5 py-4 pr-14">
          <DialogTitle className="text-base">Scheduled calendar</DialogTitle>
          <DialogDescription className="mt-1 text-xs">See reserved and blocked times before choosing your pickup in Vietnam time.</DialogDescription>
        </div>
        <div className="min-h-0 flex-1 space-y-5 overflow-y-auto px-5 py-4">
          {calendar.isLoading && <p className="text-xs text-muted-foreground">Loading schedule…</p>}
          {calendar.isError && <p role="alert" className="text-xs text-destructive">Could not load the schedule. <button type="button" className="underline" onClick={() => void calendar.refetch()}>Try again</button></p>}
          {calendar.isSuccess && <p className="text-[11px] text-muted-foreground"><span className="inline-block size-1.5 rounded-full bg-amber-500 align-middle" /> Dates with a dot contain reserved or blocked time.</p>}
          {months.map((month) => {
            const monthDays = days.filter((day) => day.startsWith(month))
            const firstWeekday = new Date(`${monthDays[0]}T00:00:00Z`).getUTCDay()
            return <section key={month} aria-label={displayDay(monthDays[0], { month: 'long', year: 'numeric' })}>
              <h3 className="mb-2 text-sm font-semibold text-foreground">{displayDay(monthDays[0], { month: 'long', year: 'numeric' })}</h3>
              <div className="grid grid-cols-7 gap-1 text-center text-[10px] text-muted-foreground">{weekDays.map((day) => <span key={day}>{day}</span>)}</div>
              <div className="mt-1 grid grid-cols-7 gap-1">
                {Array.from({ length: firstWeekday }, (_, index) => <span key={`empty-${index}`} />)}
                {monthDays.map((day) => {
                  const busy = busyDays.some((entry) => overlapsDay(entry, day))
                  return <button key={day} type="button" onClick={() => setSelectedDay(day)} aria-pressed={selectedDay === day} aria-label={`${displayDay(day, { weekday: 'long', day: 'numeric', month: 'long' })}${calendar.isSuccess ? busy ? ', has unavailable times' : ', no scheduled blocks' : ', schedule not loaded'}`} className={`relative flex min-h-11 flex-col items-center justify-center rounded-lg border text-xs font-semibold ${selectedDay === day ? 'border-[#1a8a9d] bg-[#1a8a9d] text-white' : 'border-border text-foreground hover:bg-muted'}`}>
                    {day.slice(-2).replace(/^0/, '')}
                    {busy && <span aria-hidden="true" className={`mt-0.5 size-1.5 rounded-full ${selectedDay === day ? 'bg-white' : 'bg-amber-500'}`} />}
                  </button>
                })}
              </div>
            </section>
          })}
          <section className="rounded-xl border border-border bg-muted/30 p-3">
            <h3 className="text-xs font-semibold text-foreground">{displayDay(selectedDay, { weekday: 'long', day: 'numeric', month: 'long' })}</h3>
            {calendar.isSuccess && selectedEntries.length === 0 && <p className="mt-2 text-xs text-muted-foreground">No reserved or blocked periods scheduled for this day.</p>}
            {selectedEntries.map((entry) => <div key={entry.id} className="mt-2 border-l-2 border-amber-500 pl-2 text-xs">
              <strong className="text-foreground">{entryLabel(entry.type)}</strong>
              <p className="mt-0.5 text-muted-foreground">{vietnamTime.format(new Date(entry.startTime))} – {vietnamTime.format(new Date(entry.endTime))}</p>
            </div>)}
          </section>
        </div>
        <div className="shrink-0 border-t border-border bg-background px-5 py-3">
          <Button type="button" className="h-11 w-full bg-[#1a8a9d] text-white" onClick={() => { onSelectDate(selectedDay); onClose() }}>Use this date</Button>
          <p className="mt-2 text-center text-[11px] text-muted-foreground">Your pickup time stays the same. Adjust it if it overlaps a busy period.</p>
        </div>
      </DialogContent>
    </Dialog>
  )
}
