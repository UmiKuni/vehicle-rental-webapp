import { useEffect, useRef, useState } from 'react'

declare global {
  interface Window {
    google?: { accounts: { id: { initialize: (config: { client_id: string; callback: (response: { credential?: string }) => void }) => void; renderButton: (element: HTMLElement, options: { theme: string; size: string; width: number; text: string }) => void } } }
  }
}

const clientId = import.meta.env.VITE_GOOGLE_CLIENT_ID as string | undefined

export function GoogleSignInButton({ onCredential }: { onCredential: (token: string) => void }) {
  const element = useRef<HTMLDivElement>(null)
  const [loadError, setLoadError] = useState(false)
  useEffect(() => {
    if (!clientId || !element.current) return
    let active = true
    const render = () => {
      if (!active || !element.current || !window.google) return
      window.google.accounts.id.initialize({ client_id: clientId, callback: (response) => { if (response.credential) onCredential(response.credential) } })
      window.google.accounts.id.renderButton(element.current, { theme: 'outline', size: 'large', width: Math.max(240, Math.floor(element.current.clientWidth)), text: 'continue_with' })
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
  if (!clientId) return null
  return <div className="space-y-2"><div ref={element} className="flex min-h-10 justify-center" />{loadError && <p role="alert" className="text-center text-xs text-destructive">Google sign-in did not load. Check the network connection.</p>}</div>
}
