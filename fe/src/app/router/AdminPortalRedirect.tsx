import { useEffect } from 'react'
import { useLocation } from 'react-router-dom'

const adminPortalUrl = (import.meta.env.VITE_ADMIN_PORTAL_URL ?? 'http://localhost:3001').replace(/\/$/, '')

export function AdminPortalRedirect() {
  const location = useLocation()

  useEffect(() => {
    const path = location.pathname
      .replace(/^\/admin(?=\/|$)/, '')
      .replace(/^\/dashboard(?=\/|$)/, '')
    const destination = `${adminPortalUrl}${path || '/dashboard'}${location.search}${location.hash}`
    window.location.replace(destination)
  }, [location.hash, location.pathname, location.search])

  return <div role="status" className="flex min-h-dvh items-center justify-center text-sm text-muted-foreground">Opening admin portal…</div>
}
