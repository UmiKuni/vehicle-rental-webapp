import { Bell, BellRing } from 'lucide-react'
import { useRealtimeNotifications } from '@/shared/contexts/NotificationRealtimeContext'

export default function NotificationsPage() {
  const { notifications, connectionState, isLoadingHistory, historyError, reloadHistory } = useRealtimeNotifications()
  const stateLabel = connectionState === 'connected' ? 'Live' : connectionState === 'reconnecting' ? 'Reconnecting' : connectionState === 'connecting' ? 'Connecting' : 'Offline'

  return (
    <main className="space-y-5 px-4 pt-5 pb-28">
      <div className="flex items-start justify-between"><div><h1 className="text-2xl font-bold tracking-tight text-foreground">Notifications</h1></div><div className="flex size-8 items-center justify-center rounded-xl"><BellRing size={21} /></div></div>
      <div role="status" aria-live="polite" className="flex items-center justify-between rounded-xl px-4 py-1"><span className="text-sm text-muted-foreground">Real-time connection</span><span className={`rounded-full px-2.5 py-1 text-xs font-bold ${connectionState === 'connected' ? 'bg-emerald-100 text-emerald-800' : 'bg-amber-100 text-amber-800'}`}>{stateLabel}</span></div>
      {historyError && <div role="alert" className="rounded-xl border border-destructive/25 bg-destructive/5 p-4 text-sm text-destructive">
        <p className="m-0">Could not load your saved notifications. {historyError}</p>
        <button type="button" onClick={reloadHistory} className="mt-2 font-semibold underline">Try again</button>
      </div>}
      {isLoadingHistory && notifications.length === 0 ? <p role="status" className="py-12 text-center text-sm text-muted-foreground">Loading saved notifications…</p> : notifications.length === 0 && !historyError ? <section className="flex min-h-[42vh] flex-col items-center justify-center rounded-2xl border border-dashed border-border px-6 text-center">
        <div className="flex size-14 items-center justify-center rounded-2xl bg-muted text-muted-foreground"><Bell size={24} /></div>
        <h2 className="mt-4 text-base font-bold text-foreground">No notifications yet</h2>
        <p className="mt-1 max-w-xs text-sm leading-6 text-muted-foreground">New updates will appear here and be saved to your account.</p>
      </section> : <section aria-label="Recent notifications" className="space-y-3">{notifications.map((notification) => <article key={notification.notificationId} className="flex gap-3 rounded-xl border border-border bg-card p-4"><div className="flex size-10 shrink-0 items-center justify-center rounded-xl bg-[#1a8a9d]/10 text-[#1a8a9d]"><BellRing size={18} /></div><div className="min-w-0 flex-1"><div className="flex flex-wrap items-center justify-between gap-2"><p className="m-0 text-xs font-bold uppercase tracking-wider text-[#1a8a9d]">{notification.type}</p><time className="text-xs text-muted-foreground" dateTime={notification.occurredAt}>{new Date(notification.occurredAt).toLocaleString()}</time></div><p className="mb-0 mt-1 text-sm leading-6 text-foreground">{notification.content}</p></div></article>)}</section>}
      <p className="text-center text-xs leading-5 text-muted-foreground">Your notifications are saved to your account and remain available when you sign in on another device.</p>
    </main>
  )
}
