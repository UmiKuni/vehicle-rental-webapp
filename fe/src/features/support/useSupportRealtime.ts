import { useEffect, useState } from 'react'
import { useQueryClient } from '@tanstack/react-query'
import { HubConnectionBuilder, HubConnectionState, LogLevel } from '@microsoft/signalr'
import { TOKEN_KEY } from '@/shared/constants'

export type SupportConnectionState = 'connecting' | 'connected' | 'reconnecting' | 'disconnected'

const API_BASE_URL = import.meta.env.VITE_API_BASE_URL ?? 'http://localhost:8080/api'
const HUB_URL = `${API_BASE_URL.replace(/\/api\/?$/, '').replace(/\/$/, '')}/hubs/support`
const RETRY_DELAYS = [0, 2_000, 5_000, 10_000, 30_000]

export function useSupportRealtime(userId: string | number | undefined): SupportConnectionState {
  const client = useQueryClient()
  const [connectionState, setConnectionState] = useState<SupportConnectionState>('disconnected')

  useEffect(() => {
    if (!userId) return

    let active = true
    let retrying = false
    const connection = new HubConnectionBuilder()
      .withUrl(HUB_URL, { accessTokenFactory: () => localStorage.getItem(TOKEN_KEY) ?? '' })
      .withAutomaticReconnect(RETRY_DELAYS)
      .configureLogging(import.meta.env.DEV ? LogLevel.Warning : LogLevel.Error)
      .build()

    const refreshSupport = (ticketId?: string) => {
      void client.invalidateQueries({ queryKey: ['support', 'tickets'] })
      void client.invalidateQueries({
        queryKey: ticketId ? ['support', 'ticket', ticketId] : ['support', 'ticket'],
      })
    }

    connection.on('SupportTicketUpdated', (payload: unknown) => {
      if (!payload || typeof payload !== 'object') return
      const ticketId = (payload as { ticketId?: unknown }).ticketId
      if (typeof ticketId === 'string') refreshSupport(ticketId)
    })
    connection.onreconnecting(() => {
      if (active) setConnectionState('reconnecting')
    })
    connection.onreconnected(() => {
      if (!active) return
      setConnectionState('connected')
      refreshSupport()
    })
    connection.onclose(() => {
      if (!active) return
      setConnectionState('disconnected')
      void startWithRetry()
    })

    const startWithRetry = async () => {
      if (retrying) return
      retrying = true
      let attempt = 0
      try {
        while (active && connection.state === HubConnectionState.Disconnected) {
          const delay = RETRY_DELAYS[Math.min(attempt, RETRY_DELAYS.length - 1)]
          setConnectionState(attempt === 0 ? 'connecting' : 'reconnecting')
          if (delay > 0) await new Promise((resolve) => window.setTimeout(resolve, delay))
          if (!active) return

          try {
            await connection.start()
            if (active) {
              setConnectionState('connected')
              refreshSupport()
            }
            return
          } catch {
            attempt += 1
          }
        }
      } finally {
        retrying = false
      }
    }

    void startWithRetry()

    return () => {
      active = false
      connection.off('SupportTicketUpdated')
      void connection.stop()
    }
  }, [client, userId])

  return userId ? connectionState : 'disconnected'
}
