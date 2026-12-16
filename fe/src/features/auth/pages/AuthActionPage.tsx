import { useEffect, useRef, useState } from 'react'
import { Link, useSearchParams } from 'react-router-dom'
import { authApi } from '../api/auth.api'
import { ROUTES } from '@/shared/constants'
import { Input } from '@/shared/components/ui/Input'

type Action = 'verify-email' | 'forgot-password' | 'reset-password'

export default function AuthActionPage({ action }: { action: Action }) {
  const [params] = useSearchParams()
  const token = params.get('token') ?? ''
  const [email, setEmail] = useState('')
  const [password, setPassword] = useState('')
  const [confirmPassword, setConfirmPassword] = useState('')
  const [message, setMessage] = useState('')
  const [error, setError] = useState('')
  const [busy, setBusy] = useState(false)
  const verificationAttempt = useRef('')

  useEffect(() => {
    if (action !== 'verify-email' || !token || verificationAttempt.current === token) return
    verificationAttempt.current = token
    let active = true
    authApi.verifyEmail(token).then(() => { if (active) setMessage('Your email is verified. You can now sign in.') })
      .catch(() => { if (active) setError('This verification link is invalid or expired. Request a new one from your profile.') })
    return () => { active = false }
  }, [action, token])

  const submit = async (event: React.FormEvent) => {
    event.preventDefault()
    setError('')
    setMessage('')
    setBusy(true)
    try {
      if (action === 'forgot-password') {
        await authApi.forgotPassword(email.trim())
        setMessage('If this email is registered, a password reset link will be sent shortly.')
      } else {
        if (!token) throw new Error('This reset link is missing its token.')
        if (password.length < 6) throw new Error('Use a password with at least 6 characters.')
        if (password !== confirmPassword) throw new Error('The passwords do not match.')
        await authApi.resetPassword(token, password)
        setMessage('Password updated. Sign in with your new password.')
      }
    } catch (reason) {
      setError(reason instanceof Error ? reason.message : 'This link is invalid or expired. Request a new one and try again.')
    } finally { setBusy(false) }
  }

  const title = action === 'verify-email' ? 'Email verification' : action === 'forgot-password' ? 'Reset your password' : 'Choose a new password'
  return <main className="mx-auto flex min-h-[70dvh] max-w-md items-center px-4 py-10">
    <section className="w-full rounded-2xl border border-border bg-card p-6 shadow-sm sm:p-8">
      <p className="mb-2 text-xs font-bold uppercase tracking-[.15em] text-primary">Account security</p>
      <h1 className="m-0 text-2xl font-bold text-foreground">{title}</h1>
      {action === 'verify-email' ? <p className="mt-3 text-sm text-muted-foreground">{!token ? 'The verification link is missing its token.' : error || message || 'Checking your verification link…'}</p> : <form onSubmit={(event) => void submit(event)} className="mt-5 space-y-4">
        {action === 'forgot-password' ? <label className="block space-y-1.5 text-sm font-medium">Email address<Input type="email" required autoComplete="email" value={email} onChange={(event) => setEmail(event.target.value)} placeholder="you@example.com" /></label> : <>
          <label className="block space-y-1.5 text-sm font-medium">New password<Input type="password" required minLength={6} autoComplete="new-password" value={password} onChange={(event) => setPassword(event.target.value)} /></label>
          <label className="block space-y-1.5 text-sm font-medium">Confirm new password<Input type="password" required minLength={6} autoComplete="new-password" value={confirmPassword} onChange={(event) => setConfirmPassword(event.target.value)} /></label>
        </>}
        <button disabled={busy} className="h-11 w-full rounded-xl bg-primary px-4 text-sm font-bold text-primary-foreground disabled:opacity-50">{busy ? 'Please wait…' : action === 'forgot-password' ? 'Send reset link' : 'Update password'}</button>
      </form>}
      {error && <p role="alert" className="mt-4 rounded-xl bg-destructive/10 p-3 text-sm text-destructive">{error}</p>}
      {message && <p role="status" className="mt-4 rounded-xl bg-emerald-500/10 p-3 text-sm text-emerald-700 dark:text-emerald-300">{message}</p>}
      <div className="mt-5 flex flex-wrap gap-x-4 gap-y-2 text-sm"><Link className="font-semibold text-primary hover:underline" to={ROUTES.LOGIN}>Go to sign in</Link>{action === 'reset-password' && !token && <Link className="font-semibold text-primary hover:underline" to="/forgot-password">Request a new reset link</Link>}</div>
    </section>
  </main>
}
