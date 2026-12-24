import { useState } from 'react'
import { Link, useNavigate } from 'react-router-dom'
import { useQueryClient } from '@tanstack/react-query'
import { AlertCircle, CarFront, CheckCircle2, ChevronRight, Clock3 } from 'lucide-react'
import { toast } from 'sonner'
import { authApi } from '@/features/auth/api/auth.api'
import { QUERY_KEYS, ROUTES } from '@/shared/constants'
import { useAuth } from '@/shared/contexts/AuthContext'
import { getErrorMessage } from '@/shared/lib/query-client'
import type { OwnerOnboardingStatus } from '../api/ownerOnboarding.api'

interface OwnerOnboardingCardProps {
  status?: OwnerOnboardingStatus | null
  isLoading: boolean
  isError: boolean
}

export function OwnerOnboardingCard({ status, isLoading, isError }: OwnerOnboardingCardProps) {
  const navigate = useNavigate()
  const queryClient = useQueryClient()
  const { updateUser } = useAuth()
  const [activating, setActivating] = useState(false)

  if (isLoading || isError) return null

  const handleActivateOwnerRole = async () => {
    setActivating(true)
    try {
      const me = await authApi.getMe()
      updateUser(me)
      await queryClient.invalidateQueries({ queryKey: [QUERY_KEYS.PROFILE] })
      if (me.role === 'OWNER') {
        toast.success('Owner workspace unlocked!')
        navigate(ROUTES.OWNER_DASHBOARD)
      } else {
        toast.info('Your role update is still syncing. Please try again in a moment.')
      }
    } catch (error) {
      toast.error(getErrorMessage(error))
    } finally {
      setActivating(false)
    }
  }

  if (status?.approvalStatus === 'Approved') {
    return (
      <div className="mx-4 rounded-2xl border border-emerald-200 bg-emerald-50/80 p-4 dark:border-emerald-800 dark:bg-emerald-950/30">
        <div className="flex items-start gap-3">
          <div className="flex size-10 shrink-0 items-center justify-center rounded-xl bg-emerald-500/15 text-emerald-700 dark:text-emerald-300">
            <CheckCircle2 className="size-5" />
          </div>
          <div className="min-w-0 flex-1">
            <p className="text-sm font-bold text-emerald-950 dark:text-emerald-100">Owner application approved</p>
            <p className="mt-1 text-xs leading-5 text-emerald-800 dark:text-emerald-300">
              Your account is approved to list vehicles and manage bookings as an Owner.
            </p>
            <button
              type="button"
              disabled={activating}
              onClick={() => void handleActivateOwnerRole()}
              className="mt-3 inline-flex min-h-11 items-center gap-1.5 rounded-xl bg-emerald-700 px-4 text-xs font-bold text-white transition-colors hover:bg-emerald-800 disabled:opacity-50"
            >
              {activating ? 'Activating…' : 'Open Owner workspace'}
              <ChevronRight className="size-4" />
            </button>
          </div>
        </div>
      </div>
    )
  }

  if (status?.approvalStatus === 'Pending') {
    return (
      <Link
        to={ROUTES.OWNER_ONBOARDING}
        className="mx-4 flex min-h-11 items-center gap-3 rounded-2xl border border-amber-200 bg-amber-50/70 p-4 transition-colors hover:bg-amber-50 dark:border-amber-800 dark:bg-amber-950/25"
      >
        <div className="flex size-10 shrink-0 items-center justify-center rounded-xl bg-amber-500/15 text-amber-700 dark:text-amber-300">
          <Clock3 className="size-5" />
        </div>
        <div className="min-w-0 flex-1">
          <p className="truncate text-sm font-bold text-amber-950 dark:text-amber-100">Owner application pending</p>
          <p className="mt-0.5 truncate text-xs text-amber-800 dark:text-amber-300">
            Tax code {status.taxCode} · Waiting for admin review
          </p>
        </div>
        <ChevronRight className="size-5 shrink-0 text-amber-700 dark:text-amber-300" />
      </Link>
    )
  }

  if (status?.approvalStatus === 'Rejected') {
    return (
      <Link
        to={ROUTES.OWNER_ONBOARDING}
        className="mx-4 flex min-h-11 items-center gap-3 rounded-2xl border border-rose-200 bg-rose-50/80 p-4 transition-colors hover:bg-rose-50 dark:border-rose-800 dark:bg-rose-950/25"
      >
        <div className="flex size-10 shrink-0 items-center justify-center rounded-xl bg-rose-500/15 text-rose-700 dark:text-rose-300">
          <AlertCircle className="size-5" />
        </div>
        <div className="min-w-0 flex-1">
          <p className="truncate text-sm font-bold text-rose-950 dark:text-rose-100">Owner application rejected</p>
          <p className="mt-0.5 line-clamp-2 text-xs text-rose-800 dark:text-rose-300">
            {status.rejectReason || 'Update your tax code or documents and submit again.'}
          </p>
        </div>
        <ChevronRight className="size-5 shrink-0 text-rose-700 dark:text-rose-300" />
      </Link>
    )
  }

  return (
    <Link
      to={ROUTES.OWNER_ONBOARDING}
      className="mx-4 flex min-h-11 items-center gap-3 rounded-2xl border border-border bg-card p-4 transition-colors hover:border-[#1a8a9d]/50 hover:bg-accent/40"
    >
      <div className="flex size-10 shrink-0 items-center justify-center rounded-xl bg-[#1a8a9d]/12 text-[#1a8a9d]">
        <CarFront className="size-5" />
      </div>
      <div className="min-w-0 flex-1">
        <p className="truncate text-sm font-bold text-foreground">Become a Vehicle Owner</p>
        <p className="mt-0.5 truncate text-xs text-muted-foreground">
          Submit your tax code & business documents to list vehicles
        </p>
      </div>
      <ChevronRight className="size-5 shrink-0 text-muted-foreground" />
    </Link>
  )
}
