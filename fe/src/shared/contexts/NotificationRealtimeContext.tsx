import { createContext, useCallback, useContext, useEffect, useMemo, useRef, useState } from 'react'
import type { ReactNode } from 'react'
import { HubConnectionBuilder, LogLevel } from '@microsoft/signalr'
import { toast } from 'sonner'
import { useAuth } from '@/shared/contexts/AuthContext'
import { TOKEN_KEY } from '@/shared/constants'
import { getAllNotifications, markAllNotificationsRead, markNotificationRead } from '@/features/notifications/api/notification.api'
import { getErrorMessage } from '@/shared/lib/query-client'

export interface RealtimeNotification {
  notificationId: string
  type: string
  content: string
  occurredAt: string
  isRead: boolean
}

type ConnectionState = 'connecting' | 'connected' | 'reconnecting' | 'disconnected'
interface NotificationRealtimeValue {
  notifications: RealtimeNotification[]
  connectionState: ConnectionState
  isLoadingHistory: boolean
  historyError: string | null
  reloadHistory: () => void
  markRead: (id: string) => Promise<void>
  markAllRead: () => Promise<void>
  toastAlertsEnabled: boolean
  setToastAlertsEnabled: (enabled: boolean) => void
}

const NotificationRealtimeContext = createContext<NotificationRealtimeValue | null>(null)
const API_BASE_URL = import.meta.env.VITE_API_BASE_URL ?? 'http://localhost:8080/api'
const HUB_URL = `${API_BASE_URL.replace(/\/api\/?$/, '').replace(/\/$/, '')}/hubs/notifications`
const TOAST_PREFERENCE_STORAGE_PREFIX = 'vehicle-rental-notification-toasts'

function mergeNotifications(...groups: RealtimeNotification[]): RealtimeNotification[] {
  const unique = new Map<string, RealtimeNotification>()
  for (const notification of groups) {
    if (!unique.has(notification.notificationId)) unique.set(notification.notificationId, notification)
  }
  return [...unique.values()].sort((left, right) => (
    new Date(right.occurredAt).getTime() - new Date(left.occurredAt).getTime()
  ))
}

function readToastPreference(ownerId: string): boolean {
  try {
    return localStorage.getItem(`${TOAST_PREFERENCE_STORAGE_PREFIX}:${ownerId}`) !== 'false'
  } catch {
    return true
  }
}

export function NotificationRealtimeProvider({ children }: { children: ReactNode }) {
  const { user } = useAuth()
  const userId = user?.id
  const ownerId = userId === undefined || userId === null ? null : String(userId)
  const [received, setReceived] = useState<Array<RealtimeNotification & { ownerId: string }>>([])
  const [connection, setConnection] = useState<{ ownerId: string | null; state: ConnectionState }>({ ownerId: null, state: 'disconnected' })
  const [history, setHistory] = useState<{ ownerId: string | null; reloadKey: number; error: string | null }>({
    ownerId: null,
    reloadKey: -1,
    error: null,
  })
  const [historyReloadKey, setHistoryReloadKey] = useState(0)
  const [toastPreferences, setToastPreferences] = useState<Record<string, boolean>>({})
  const toastAlertsEnabled = ownerId
    ? (toastPreferences[ownerId] ?? readToastPreference(ownerId))
    : true
  const toastAlertsEnabledRef = useRef(toastAlertsEnabled)

  useEffect(() => {
    toastAlertsEnabledRef.current = toastAlertsEnabled
  }, [toastAlertsEnabled])

  const setToastAlertsEnabled = useCallback(
    (enabled: boolean) => {
      if (!ownerId) return

      toastAlertsEnabledRef.current = enabled
      setToastPreferences((current) => ({ ...current, [ownerId]: enabled }))
      try {
        localStorage.setItem(`${TOAST_PREFERENCE_STORAGE_PREFIX}:${ownerId}`, String(enabled))
      } catch {
        toast.error('Could not save your notification alert preference on this device.')
      }
    },
    [ownerId]
  )

  useEffect(() => {
    if (!ownerId) return

    let active = true
    getAllNotifications()
      .then((items) => {
        if (!active) return
        const stored = items.map((item) => ({
          notificationId: item.id,
          type: item.type,
          content: item.content,
          occurredAt: item.createdAt,
          isRead: item.isRead,
        }))
        setReceived((current) => {
          const currentForOwner = current.filter((item) => item.ownerId === ownerId)
          const merged = mergeNotifications(...stored, ...currentForOwner)
          return [...merged.map((item) => ({ ...item, ownerId })), ...current.filter((item) => item.ownerId !== ownerId)]
        })
        setHistory({ ownerId, reloadKey: historyReloadKey, error: null })
      })
      .catch((error: unknown) => {
        if (active) setHistory({ ownerId, reloadKey: historyReloadKey, error: getErrorMessage(error) })
      })

    return () => { active = false }
  }, [ownerId, historyReloadKey])

  useEffect(() => {
    if (!ownerId) return

    let active = true
    const connection = new HubConnectionBuilder()
      .withUrl(HUB_URL, { accessTokenFactory: () => localStorage.getItem(TOKEN_KEY) ?? '' })
      .withAutomaticReconnect([0, 2_000, 5_000, 10_000, 30_000])
      .configureLogging(import.meta.env.DEV ? LogLevel.Warning : LogLevel.Error)
      .build()

    connection.on('ReceiveNotification', (payload: unknown) => {
      if (!payload || typeof payload !== 'object') return
      const value = payload as Partial<RealtimeNotification>
      if (typeof value.notificationId !== 'string' || typeof value.content !== 'string' || typeof value.type !== 'string') return
      const notification: RealtimeNotification = {
        notificationId: value.notificationId,
        content: value.content,
        type: value.type,
        occurredAt: typeof value.occurredAt === 'string' ? value.occurredAt : new Date().toISOString(),
        isRead: false,
      }
      setReceived((current) => {
        const currentForOwner = current.filter((item) => item.ownerId === ownerId)
        const nextForOwner = mergeNotifications(notification, ...currentForOwner)
        return [...nextForOwner.map((item) => ({ ...item, ownerId })), ...current.filter((item) => item.ownerId !== ownerId)]
      })
      if (toastAlertsEnabledRef.current) {
        toast.info(notification.content, { id: notification.notificationId })
      }
    })
    connection.onreconnecting(() => { if (active) setConnection({ ownerId, state: 'reconnecting' }) })
    connection.onreconnected(() => { if (active) setConnection({ ownerId, state: 'connected' }) })
    connection.onclose(() => { if (active) setConnection({ ownerId, state: 'disconnected' }) })

    const retryDelays = [0, 2_000, 5_000, 10_000, 30_000]
    const startWithRetry = async () => {
      let attempt = 0
      while (active && connection.state === 'Disconnected') {
        const delay = retryDelays[Math.min(attempt, retryDelays.length - 1)]
        if (delay > 0) {
          setConnection({ ownerId, state: 'reconnecting' })
          await new Promise((resolve) => setTimeout(resolve, delay))
        }
        if (!active) return

        try {
          await connection.start()
          if (active) setConnection({ ownerId, state: 'connected' })
          return
        } catch {
          attempt += 1
        }
      }
    }

    void startWithRetry()

    return () => {
      active = false
      void connection.stop()
    }
  }, [ownerId])

  const notifications = useMemo(() => {
    if (!ownerId) return []
    return received.filter((item) => item.ownerId === ownerId)
  }, [received, ownerId])
  const connectionState: ConnectionState = !ownerId ? 'disconnected' : connection.ownerId === ownerId ? connection.state : 'connecting'
  const isLoadingHistory = !!ownerId && (history.ownerId !== ownerId || history.reloadKey !== historyReloadKey)
  const historyError = ownerId && history.ownerId === ownerId && history.reloadKey === historyReloadKey ? history.error : null
  const reloadHistory = useCallback(() => setHistoryReloadKey((key) => key + 1), [])
  const markRead = useCallback(async (id: string) => {
    await markNotificationRead(id)
    setReceived((current) => current.map((item) => item.ownerId === ownerId && item.notificationId === id ? { ...item, isRead: true } : item))
  }, [ownerId])
  const markAllRead = useCallback(async () => {
    await markAllNotificationsRead()
    setReceived((current) => current.map((item) => item.ownerId === ownerId ? { ...item, isRead: true } : item))
  }, [ownerId])
  const value = useMemo(() => ({
    notifications,
    connectionState,
    isLoadingHistory,
    historyError,
    reloadHistory,
    markRead,
    markAllRead,
    toastAlertsEnabled,
    setToastAlertsEnabled,
  }), [notifications, connectionState, isLoadingHistory, historyError, reloadHistory, markRead, markAllRead, toastAlertsEnabled, setToastAlertsEnabled])
  return <NotificationRealtimeContext.Provider value={value}>{children}</NotificationRealtimeContext.Provider>
}

// eslint-disable-next-line react-refresh/only-export-components
export function useRealtimeNotifications() {
  const context = useContext(NotificationRealtimeContext)
  if (!context) throw new Error('useRealtimeNotifications must be used within NotificationRealtimeProvider')
  return context
}
