import { useEffect, useRef, useState } from 'react'
import { CircleAlert } from 'lucide-react'

declare global {
  interface Window {
    google?: { accounts: { id: { initialize: (config: { client_id: string; callback: (response: { credential?: string }) => void }) => void; renderButton: (element: HTMLElement, options: { theme: 'outline' | 'filled_blue' | 'filled_black'; size: 'large'; shape: 'rect' | 'pill'; width: number; text: 'continue_with' | 'signin_with' }) => void } } }
  }
}

const clientId = import.meta.env.VITE_GOOGLE_CLIENT_ID as string | undefined

function GoogleMark() {
  return (
    <svg aria-hidden="true" viewBox="0 0 48 48" className="size-[18px] shrink-0">
      <path fill="#4285F4" d="M43.6 24.5c0-1.4-.1-2.8-.4-4.1H24v7.8h11a9.4 9.4 0 0 1-4.1 6.2v5.1h6.6c3.9-3.6 6.1-8.8 6.1-15Z" />
      <path fill="#34A853" d="M24 44c5.5 0 10.1-1.8 13.5-4.9l-6.6-5.1c-1.8 1.2-4.1 2-6.9 2-5.3 0-9.8-3.6-11.4-8.4H5.8v5.3A20 20 0 0 0 24 44Z" />
      <path fill="#FBBC05" d="M12.6 27.6a12 12 0 0 1 0-7.2v-5.3H5.8a20 20 0 0 0 0 17.8l6.8-5.3Z" />
      <path fill="#EA4335" d="M24 12c3 0 5.7 1 7.8 3.1l5.8-5.8C34.1 6 29.5 4 24 4A20 20 0 0 0 5.8 15.1l6.8 5.3C14.2 15.6 18.7 12 24 12Z" />
    </svg>
  )
}

export function GoogleSignInButton({ onCredential }: { onCredential: (token: string) => void }) {
  const element = useRef<HTMLDivElement>(null)
  const [loadError, setLoadError] = useState(false)
  const [showUnavailableMessage, setShowUnavailableMessage] = useState(false)
  useEffect(() => {
    if (!clientId?.trim() || !element.current) return
    let active = true
    const render = () => {
      if (!active || !element.current || !window.google) return
      window.google.accounts.id.initialize({ client_id: clientId.trim(), callback: (response) => { if (response.credential) onCredential(response.credential) } })
      window.google.accounts.id.renderButton(element.current, {
        theme: 'outline',
        size: 'large',
        shape: 'rect',
        width: Math.max(200, Math.floor(element.current.clientWidth)),
        text: 'signin_with',
      })
    }
    if (window.google) render()
    else {
      let script = document.querySelector<HTMLScriptElement>('script[data-google-identity]')
      if (!script) {
        script = document.createElement('script')
        script.src = 'https://accounts.google.com/gsi/client'
        script.async = true
        script.defer = true
        script.dataset.googleIdentity = 'true'
        document.head.appendChild(script)
      }
      script.addEventListener('load', render, { once: true })
      script.addEventListener('error', () => { if (active) setLoadError(true) }, { once: true })
    }
    return () => { active = false }
  }, [onCredential])
  const unavailableMessage = !clientId?.trim()
    ? 'Google sign-in is unavailable. Please use email and password.'
    : loadError
      ? 'Google sign-in could not load. Please try again or use email and password.'
      : null

  return (
    <div className="space-y-1.5">
      <div className="flex items-center gap-2 py-0 text-xs font-medium text-muted-foreground" aria-hidden="true">
        <span className="h-px flex-1 bg-border" />
        or
        <span className="h-px flex-1 bg-border" />
      </div>
      {unavailableMessage ? (
        <>
          <button
            type="button"
            onClick={() => setShowUnavailableMessage(true)}
            aria-describedby={showUnavailableMessage ? 'google-sign-in-error' : undefined}
            className="flex h-11 w-full items-center justify-center gap-2.5 rounded-xl border border-[#dbe3ef] bg-white text-sm font-semibold text-[#14233b] shadow-[0_1px_2px_rgba(16,24,40,.06)] transition-colors hover:bg-[#f8fbff] hover:border-[#c8d7ea] focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-[#4285f4]/30"
          >
            <GoogleMark />
            Sign in with Google
          </button>
          {showUnavailableMessage && (
            <p id="google-sign-in-error" role="alert" className="flex items-center justify-center gap-1.5 text-center text-xs text-destructive">
              <CircleAlert size={14} aria-hidden="true" />
              {unavailableMessage}
            </p>
          )}
        </>
      ) : (
        <div ref={element} className="flex min-h-11 w-full justify-center overflow-hidden rounded-lg [&_iframe]:max-w-full" />
      )}
    </div>
  )
}
