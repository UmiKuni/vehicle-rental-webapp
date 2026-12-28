import { useRef } from 'react'
import { CalendarDays } from 'lucide-react'

interface NativeDateTimeInputProps {
  label: string
  type: 'date' | 'datetime-local'
  value: string
  onChange: (value: string) => void
  min?: string
  max?: string
  required?: boolean
  className?: string
}

function displayValue(value: string, type: NativeDateTimeInputProps['type']) {
  if (!value) return type === 'date' ? 'Select date' : 'Select date and time'
  const date = new Date(type === 'date' ? `${value}T12:00:00` : value)
  if (Number.isNaN(date.getTime())) return 'Select date and time'
  return date.toLocaleString('en-GB', type === 'date'
    ? { day: 'numeric', month: 'short', year: 'numeric' }
    : { day: 'numeric', month: 'short', year: 'numeric', hour: '2-digit', minute: '2-digit', hour12: false })
}

export function NativeDateTimeInput({ label, type, value, onChange, min, max, required, className = '' }: NativeDateTimeInputProps) {
  const inputRef = useRef<HTMLInputElement>(null)

  const handleClick = (event: React.MouseEvent<HTMLInputElement>) => {
    const input = inputRef.current
    if (!input || typeof input.showPicker !== 'function') return
    event.preventDefault()
    try {
      input.showPicker()
    } catch {
      input.focus()
    }
  }

  return (
    <span className={`native-date-time-control ${className}`}>
      <CalendarDays size={17} aria-hidden="true" />
      <span aria-hidden="true" className={value ? '' : 'text-muted-foreground'}>{displayValue(value, type)}</span>
      <input
        ref={inputRef}
        type={type}
        aria-label={label}
        value={value}
        min={min}
        max={max}
        required={required}
        onClick={handleClick}
        onChange={(event) => onChange(event.target.value)}
      />
    </span>
  )
}
