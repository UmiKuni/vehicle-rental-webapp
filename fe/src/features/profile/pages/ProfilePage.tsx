import { useState } from 'react'
import { Link } from 'react-router-dom'
import {
  ShieldAlert, ChevronRight, LogOut, User, Mail, Shield,
  AlertTriangle, Clock, Settings, CreditCard, Bell, Pencil, FileImage,
} from 'lucide-react'
import { useProfile, useKycStatus } from '../hooks/useProfile'
import { useAuth } from '@/shared/contexts/AuthContext'
import { VerificationBadge } from '../components/VerificationBadge'
import { ROUTES } from '@/shared/constants'
import { cn } from '@/shared/utils'
import { getInitials } from '@/shared/utils'
import { ThemeToggle } from '@/shared/components/common/ThemeToggle'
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

function KycPendingBanner({ kyc }: { kyc: NonNullable<ReturnType<typeof useKycStatus>['data']> }) {
  const documentState = (type: 'CCCD' | 'GPLX', verified: boolean) => {
    if (verified) return 'Verified'
    const status = kyc.documents?.find((document) => document.type === type)?.verificationStatus.toLowerCase()
    if (status === 'pending') return 'Awaiting administrator review'
    if (status === 'rejected') return 'Rejected — resubmission needed'
    return 'Not submitted'
  }

  return (
    <div className="mx-4 rounded-2xl border border-amber-200 bg-amber-50 dark:border-amber-800 dark:bg-amber-950/30 p-4">
      <div className="flex items-start gap-3">
        <Clock className="size-5 text-amber-600 dark:text-amber-400 shrink-0 mt-0.5" />
        <div>
          <p className="text-sm font-semibold text-amber-800 dark:text-amber-300">
            Verification in progress
          </p>
          <p className="mt-1 text-xs text-amber-700 dark:text-amber-400 leading-relaxed">
            National ID: {documentState('CCCD', Boolean(kyc.isIdVerified))}.{' '}
            Driver's license: {documentState('GPLX', Boolean(kyc.isDriverLicenseVerified))}.
          </p>
        </div>
      </div>
    </div>
  )
}

function KycUnverifiedCta() {
  return (
    <div className="mx-4">
      <div className="rounded-2xl overflow-hidden">
        {/* Gradient header */}
        <div className="bg-gradient-to-br from-[#0c1017] to-[#1a3040] p-5">
          <div className="flex items-center gap-3 mb-3">
            <div className="flex h-10 w-10 items-center justify-center rounded-xl bg-white/10">
              <ShieldAlert className="size-5 text-[#22d3ee]" />
            </div>
            <div>
              <p className="text-sm font-bold text-white">Account Verification</p>
              <p className="text-xs text-zinc-400">To rent vehicles, please verify your identity</p>
            </div>
          </div>
          <div className="flex gap-2 text-xs text-zinc-400">
            {['Easy Vehicle Rental', 'Fast Checkout', 'Priority Support'].map((b) => (
              <span key={b} className="flex items-center gap-1">
                <span className="size-1 rounded-full bg-[#22d3ee]" />
                {b}
              </span>
            ))}
          </div>
        </div>
        {/* CTA button */}
        <Link
          to={ROUTES.PROFILE_VERIFY}
          className="flex items-center justify-between bg-[#1a8a9d] px-5 py-3.5 transition-colors hover:bg-[#147485] active-press"
        >
          <span className="text-sm font-bold text-white">Start Verification Now</span>
          <ChevronRight className="size-5 text-white/80" />
        </Link>
      </div>
    </div>
  )
}

function KycRejectedBanner({ reason }: { reason?: string }) {
  return (
    <div className="mx-4 rounded-2xl border border-red-200 bg-red-50 dark:border-red-800 dark:bg-red-950/30 p-4">
      <div className="flex items-start gap-3">
        <AlertTriangle className="size-5 text-red-600 dark:text-red-400 shrink-0 mt-0.5" />
        <div className="flex-1">
          <p className="text-sm font-semibold text-red-800 dark:text-red-300">Profile Rejected</p>
          {reason && <p className="mt-1 text-xs text-red-700 dark:text-red-400">{reason}</p>}
          <Link
            to={ROUTES.PROFILE_VERIFY}
            className="mt-2 inline-flex items-center gap-1 text-xs font-semibold text-red-700 dark:text-red-400 hover:underline"
          >
            Resubmit Profile <ChevronRight className="size-3" />
          </Link>
        </div>
      </div>
    </div>
  )
}

function InfoRow({ icon: Icon, label, value }: { icon: typeof User; label: string; value?: string }) {
  if (!value) return null
  return (
    <div className="flex items-start gap-3 py-2.5 border-b border-border last:border-0">
      <Icon className="size-4 text-muted-foreground shrink-0 mt-0.5" />
      <div className="min-w-0">
        <p className="text-[11px] text-muted-foreground">{label}</p>
        <p className="text-sm font-medium text-foreground truncate">{value}</p>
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
  return <div className="mx-4 rounded-2xl border border-amber-200 bg-amber-50 p-4 dark:border-amber-800 dark:bg-amber-950/30">
    <p className="m-0 text-sm font-semibold text-amber-900 dark:text-amber-200">Verify your email address</p>
    <p className="mb-0 mt-1 text-xs leading-5 text-amber-800 dark:text-amber-300">{sent ? `A verification link was sent to ${email}.` : `Confirm ${email} to secure your account and receive account updates.`}</p>
    {failed && <p role="alert" className="mb-0 mt-2 text-xs text-red-700">Could not request a verification email. Try again.</p>}
    {!sent && <button type="button" disabled={sending} onClick={() => void resend()} className="mt-3 min-h-10 rounded-lg bg-amber-700 px-4 text-xs font-bold text-white disabled:opacity-50">{sending ? 'Sending…' : 'Resend verification email'}</button>}
  </div>
}

// ─── Main Profile Page ────────────────────────────────────────────────────────
export default function ProfilePage() {
  const { user, logout } = useAuth()
  const { data: profile, isLoading: profileLoading } = useProfile()
  const isCustomer = user?.role === 'CUSTOMER'
  const { data: kyc, isLoading: kycLoading } = useKycStatus(isCustomer)

  if (profileLoading || (isCustomer && kycLoading)) return <ProfileSkeleton />

  const kycStatus = isCustomer ? kyc?.status ?? 'UNVERIFIED' : undefined

  return (
    <div className="pb-24 space-y-4">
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
            <p className="text-xs text-muted-foreground truncate">@{user?.username} · {user?.role}</p>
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

      {/* ── Quick Dev/Demo State Switcher ── */}

      {/* ── KYC Status Banner ── */}
      {isCustomer && kycStatus === 'UNVERIFIED' && <KycUnverifiedCta />}
      {isCustomer && kycStatus === 'PENDING' && <KycPendingBanner kyc={kyc!} />}
      {isCustomer && kycStatus === 'REJECTED' && <KycRejectedBanner reason={kyc?.rejectionReason} />}

      {/* ── Account Info Card ── */}
      <div className="mx-4 flex items-center justify-between gap-3 rounded-2xl border border-border bg-card p-4">
        <div>
          <p className="text-sm font-semibold text-foreground">Appearance</p>
          <p className="mt-1 text-xs text-muted-foreground">Choose light or dark mode</p>
        </div>
        <ThemeToggle />
      </div>

      <div className="mx-4 rounded-2xl border border-border bg-card p-4 space-y-0.5">
        <p className="text-[11px] font-semibold text-muted-foreground uppercase tracking-wider mb-2">
          Account Information
        </p>
        <InfoRow icon={User} label="Full Name" value={profile?.fullName ?? user?.fullName} />
        <InfoRow icon={Mail} label="Email" value={profile?.email ?? user?.email} />
        <InfoRow icon={Shield} label="Role" value={user?.role} />
      </div>

      {/* ── KYC Info Card (if verified or pending) ── */}
      {isCustomer && (kycStatus === 'VERIFIED' || kycStatus === 'PENDING' || kycStatus === 'REJECTED') && kyc && (
        <div className="mx-4 rounded-2xl border border-border bg-card p-4">
          <p className="text-[11px] font-semibold text-muted-foreground uppercase tracking-wider mb-2">
            Verification Profile
          </p>
          <InfoRow icon={CreditCard} label="National ID" value={kyc.documents?.find((document) => document.type === 'CCCD')?.verificationStatus ?? 'Not submitted'} />
          <InfoRow icon={Shield} label="Driver's license" value={kyc.documents?.find((document) => document.type === 'GPLX')?.verificationStatus ?? 'Not submitted'} />
          {kyc.documents?.map((document) => <InfoRow key={document.documentId} icon={FileImage} label={`${document.type} document`} value={document.verificationStatus} />)}
        </div>
      )}

      {/* ── Actions ── */}
      <div className="mx-4 rounded-2xl border border-border bg-card divide-y divide-border overflow-hidden">
        <Link to={ROUTES.PROFILE_EDIT} className="flex w-full items-center gap-3 px-4 py-3.5 text-foreground hover:bg-muted/60 transition-colors">
          <Settings className="size-4 shrink-0" />
          <span className="text-sm font-semibold">Edit profile</span>
        </Link>
        {isCustomer && <Link to={ROUTES.NOTIFICATIONS} className="flex w-full items-center gap-3 px-4 py-3.5 text-foreground hover:bg-muted/60 transition-colors">
          <Bell className="size-4 shrink-0" />
          <span className="text-sm font-semibold">Notifications</span>
        </Link>}
        <button
          onClick={logout}
          className="flex w-full items-center gap-3 px-4 py-3.5 text-destructive hover:bg-destructive/5 transition-colors"
        >
          <LogOut className="size-4 shrink-0" />
          <span className="text-sm font-semibold">Log Out</span>
        </button>
      </div>
    </div>
  )
}
