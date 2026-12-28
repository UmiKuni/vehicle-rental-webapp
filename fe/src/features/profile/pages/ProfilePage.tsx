import { useState } from 'react'
import { Link } from 'react-router-dom'
import {
  ShieldAlert, ChevronRight, LogOut, BellOff,
  Bell, Pencil,
} from 'lucide-react'
import { useProfile, useKycStatus } from '../hooks/useProfile'
import { useOwnerOnboardingStatus } from '../hooks/useOwnerOnboarding'
import { useAuth } from '@/shared/contexts/AuthContext'
import { useTheme } from '@/shared/contexts/ThemeContext'
import { useRealtimeNotifications } from '@/shared/contexts/NotificationRealtimeContext'
import { VerificationBadge } from '../components/VerificationBadge'
import { AccountProfileCard } from '../components/AccountProfileCard'
import { OwnerOnboardingCard } from '../components/OwnerOnboardingCard'
import { ProfileSettingRow } from '../components/ProfileSettingRow'
import { ROUTES } from '@/shared/constants'
import { cn } from '@/shared/utils'
import { getInitials } from '@/shared/utils'
import { ThemeToggle } from '@/shared/components/common/ThemeToggle'
import {
  Dialog,
  DialogContent,
  DialogDescription,
  DialogTitle,
} from '@/shared/components/ui/Dialog'
import { authApi } from '@/features/auth/api/auth.api'

// ─── Sub-components to keep this file under 250 lines ────────────────────────

function ProfileSkeleton() {
  return (
    <div className="animate-pulse space-y-4">
      <div className="h-32 bg-muted rounded-2xl" />
      <div className="h-20 bg-muted rounded-2xl" />
      <div className="h-40 bg-muted rounded-2xl" />
    </div>
  )
}

function KycUnverifiedCta() {
  return (
    <div className="mx-4">
      <div className="rounded-b-3xl rounded-t-md overflow-hidden">
        {/* Gradient header */}
        <div className="bg-gradient-to-br from-[#0c1017] to-[#1a3040] p-5">
          <div className="flex items-center gap-3">
            <div className="flex h-10 w-10 items-center justify-center rounded-xl bg-white/10">
              <ShieldAlert className="size-5 text-[#22d3ee]" />
            </div>
            <div>
              <p className="text-sm font-bold text-white">Need Account Verification</p>
              <p className="text-xs text-zinc-400">To rent vehicles, please verify your identity first</p>
            </div>
          </div>
        </div>
        {/* CTA button */}
        <Link
          to={ROUTES.PROFILE_VERIFY}
          className="flex items-center justify-between bg-[#1a8a9d] px-5 py-3.5 transition-colors hover:bg-[#147485]"
        >
          <span className="text-sm font-bold text-white">Start Verification Now</span>
          <ChevronRight className="size-5 text-white/80" />
        </Link>
      </div>
    </div>
  )
}

function EmailVerificationBanner({ email }: { email: string }) {
  const [sending, setSending] = useState(false)
  const [sent, setSent] = useState(false)
  const [failed, setFailed] = useState(false)
  const resend = async () => {
    setSending(true)
    setFailed(false)
    try { await authApi.resendVerification(email); setSent(true) }
    catch { setFailed(true) }
    finally { setSending(false) }
  }
  return <div className="mx-4 rounded-md border border-amber-200 bg-amber-50 p-4 dark:border-amber-800 dark:bg-amber-950/30">
    <p className="m-0 text-sm font-semibold text-amber-900 dark:text-amber-200">Verify your email address</p>
    <p className="mb-0 mt-1 text-xs leading-5 text-amber-800 dark:text-amber-300">{sent ? `A verification link was sent to ${email}.` : `Confirm ${email} to secure your account and receive account updates.`}</p>
    {failed && <p role="alert" className="mb-0 mt-2 text-xs text-red-700">Could not request a verification email. Try again.</p>}
    {!sent && <button type="button" disabled={sending} onClick={() => void resend()} className="mt-3 min-h-10 rounded-lg bg-amber-700 px-4 text-xs font-bold text-white disabled:opacity-50">{sending ? 'Sending…' : 'Resend verification email'}</button>}
  </div>
}

function NotificationToggle() {
  const { toastAlertsEnabled, setToastAlertsEnabled } = useRealtimeNotifications()
  const { resolvedTheme } = useTheme()
  const isDark = resolvedTheme === 'dark'

  return (
    <button
      type="button"
      role="switch"
      aria-checked={toastAlertsEnabled}
      aria-label="Notification pop-up alerts"
      title={`Turn ${toastAlertsEnabled ? 'off' : 'on'} notification alerts`}
      onClick={() => setToastAlertsEnabled(!toastAlertsEnabled)}
      className="inline-flex min-h-11 items-center gap-2.5 rounded-full border px-3.5 text-sm font-bold shadow-sm transition hover:brightness-95 focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-[#1a8a9d]"
      style={{
        color: isDark ? '#f8fafc' : '#0f172a',
        backgroundColor: isDark ? '#18181b' : '#ffffff',
        borderColor: isDark ? '#52525b' : '#cbd5e1',
      }}
    >
      {toastAlertsEnabled ? (
        <Bell size={17} className="text-[#168b9a]" aria-hidden="true" />
      ) : (
        <BellOff size={17} className="text-muted-foreground" aria-hidden="true" />
      )}
      <span>{toastAlertsEnabled ? 'On' : 'Off'}</span>
      <span
        aria-hidden="true"
        className="relative h-6 w-11 shrink-0 rounded-full transition-colors"
        style={{ backgroundColor: toastAlertsEnabled ? '#168b9a' : '#64748b' }}
      >
        <span
          className="absolute left-0.5 top-0.5 size-5 rounded-full bg-white shadow transition-transform duration-200"
          style={{ transform: `translateX(${toastAlertsEnabled ? 20 : 0}px)` }}
        />
      </span>
    </button>
  )
}

// ─── Main Profile Page ────────────────────────────────────────────────────────
export default function ProfilePage() {
  const { user, logout } = useAuth()
  const [logoutDialogOpen, setLogoutDialogOpen] = useState(false)
  const { data: profile, isLoading: profileLoading } = useProfile()
  const isCustomer = user?.role === 'CUSTOMER'
  const { data: kyc, isLoading: kycLoading } = useKycStatus(isCustomer)
  const ownerOnboarding = useOwnerOnboardingStatus(isCustomer)

  if (profileLoading || (isCustomer && kycLoading)) return <ProfileSkeleton />

  const kycStatus = isCustomer ? kyc?.status ?? 'UNVERIFIED' : undefined

  return (
    <div className="pb-24 space-y-3">
      {/* ── Profile Hero ── */}
      <div className="relative px-4 pt-6 pb-4">
        <div className="flex items-center gap-4">
          {/* Avatar */}
          <div className="relative">
            <div className="flex h-16 w-16 items-center justify-center rounded-2xl bg-gradient-to-br from-[#1a8a9d] to-[#0c6b80] text-xl font-bold text-white shadow-md">
              {getInitials(user?.fullName ?? 'U')}
            </div>
            <div
              className={cn(
                'absolute -bottom-1 -right-1 h-4 w-4 rounded-full border-2 border-background',
                kycStatus === 'VERIFIED' ? 'bg-emerald-500' : isCustomer ? 'bg-zinc-400' : 'bg-slate-300'
              )}
            />
          </div>

          {/* Name & role */}
          <div className="min-w-0 flex-1">
            <h1 className="text-lg font-bold text-foreground truncate">
              {profile?.fullName ?? user?.fullName ?? 'User'}
            </h1>
            <p className="text-xs text-muted-foreground truncate">@{user?.username}</p>
            <div className="mt-1.5">
              {isCustomer && kycStatus && <VerificationBadge status={kycStatus} size="sm" />}
            </div>
          </div>

          {/* Settings icon */}
          <Link to={ROUTES.PROFILE_EDIT} aria-label="Edit profile" className="rounded-full p-2 hover:bg-accent transition-colors">
            <Pencil className="size-5 text-muted-foreground" />
          </Link>
        </div>
      </div>

      {user?.emailVerified === false && user.email && <EmailVerificationBanner email={user.email} />}

      {/* ── KYC Status Banner ── */}
      {isCustomer && kycStatus === 'UNVERIFIED' && <KycUnverifiedCta />}

      {/* ── Customer -> Owner Onboarding CTA ── */}
      {isCustomer && (
        <OwnerOnboardingCard
          status={ownerOnboarding.data}
          isLoading={ownerOnboarding.isPending}
          isError={ownerOnboarding.isError}
        />
      )}

      {/* ── Account Info Card ── */}    
      <AccountProfileCard
        fullName={profile?.fullName ?? user?.fullName}
        email={profile?.email ?? user?.email}
        emailVerified={user?.emailVerified}
        phone={profile?.phone}
        role={user?.role}
        isCustomer={isCustomer}
        kyc={kyc}
        kycStatus={kycStatus}
      />

      {/* ── Settings ── */}
      <ProfileSettingRow title="Appearance" description="Choose light or dark mode">
        <ThemeToggle />
      </ProfileSettingRow>
      <ProfileSettingRow title="Notification alerts" description="Control notification pop-up alerts">
        <NotificationToggle />
      </ProfileSettingRow>

      {/* ── Actions ── */}
      <div className="mx-4 rounded-2xl border border-border bg-card divide-y divide-border overflow-hidden">
        <button
          type="button"
          onClick={() => setLogoutDialogOpen(true)}
          className="flex justify-center w-full items-center gap-3 px-4 py-3.5 text-destructive hover:bg-destructive/5 transition-colors"
        >
          <LogOut className="size-4 shrink-0" />
          <span className="text-sm font-semibold">Log Out</span>
        </button>
      </div>
      <Dialog open={logoutDialogOpen} onOpenChange={setLogoutDialogOpen}>
        <DialogContent className="w-[calc(100%-2rem)] max-w-sm">
          <DialogTitle>Log out?</DialogTitle>
          <DialogDescription className="mt-2">
            Are you sure you want to log out of your account?
          </DialogDescription>
          <div className="mt-6 flex justify-end gap-2">
            <button
              type="button"
              onClick={() => setLogoutDialogOpen(false)}
              className="min-h-11 rounded-lg border border-border px-4 text-sm font-semibold text-foreground hover:bg-muted focus-visible:outline focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-ring"
            >
              Cancel
            </button>
            <button
              type="button"
              onClick={() => {
                setLogoutDialogOpen(false)
                void logout()
              }}
              className="min-h-11 rounded-lg bg-destructive px-4 text-sm font-semibold text-destructive-foreground hover:bg-destructive/90 focus-visible:outline focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-ring"
            >
              Log out
            </button>
          </div>
        </DialogContent>
      </Dialog>
    </div>
  )
}
