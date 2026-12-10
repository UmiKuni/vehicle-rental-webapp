import * as Dialog from '@radix-ui/react-dialog'
import { AlertCircle, CalendarDays, Inbox, LoaderCircle, X } from 'lucide-react'
import type { ReactNode } from 'react'
import { errorMessage } from './api'

export function Loading() {
  return <div className="state" role="status"><LoaderCircle className="spin" size={22} /><span>Loading…</span></div>
}
export function Empty({ children }: { children: ReactNode }) {
  return <div className="state"><Inbox size={28} /><span>{children}</span></div>
}
export function Failure({ error, retry }: { error: unknown; retry?: () => void }) {
  return <div className="error" role="alert"><AlertCircle size={18} /><span>{errorMessage(error)}</span>{retry && <button className="button secondary" onClick={retry}>Retry</button>}</div>
}
export function Modal({ title, description, children, onClose, busy = false }: {
  title: string; description: string; children: ReactNode; onClose: () => void; busy?: boolean
}) {
  return <Dialog.Root open onOpenChange={open => { if (!open && !busy) onClose() }}>
    <Dialog.Portal><Dialog.Overlay className="overlay" /><Dialog.Content className="modal" onOpenAutoFocus={event => { event.preventDefault(); (event.currentTarget as HTMLElement).focus() }} onEscapeKeyDown={e => { if (busy) e.preventDefault() }} onPointerDownOutside={e => e.preventDefault()}>
      <Dialog.Title className="modal-title">{title}</Dialog.Title>
      <Dialog.Description className="muted">{description}</Dialog.Description>
      <Dialog.Close className="icon-button modal-close" aria-label="Close dialog" disabled={busy}><X size={18} /></Dialog.Close>
      {children}
    </Dialog.Content></Dialog.Portal>
  </Dialog.Root>
}
export function Status({ value }: { value: string }) {
  return <span className={`badge ${value === 'Published' ? 'green' : value === 'PendingApproval' ? 'amber' : ''}`}>{value === 'PendingApproval' ? 'Pending approval' : value}</span>
}

export function DateTimeInput({ label, value, onChange }: { label: string; value: string; onChange: (value: string) => void }) {
  const parsed = value ? new Date(value) : null
  const display = parsed && !Number.isNaN(parsed.getTime())
    ? parsed.toLocaleString('en-GB', { day: 'numeric', month: 'short', year: 'numeric', hour: '2-digit', minute: '2-digit', hour12: false })
    : 'Select date and time'
  return <span className="admin-date-time-control">
    <CalendarDays size={16} aria-hidden="true" />
    <span aria-hidden="true" className={value ? '' : 'text-muted-foreground'}>{display}</span>
    <input type="datetime-local" aria-label={label} value={value} onChange={event => onChange(event.target.value)} />
  </span>
}
