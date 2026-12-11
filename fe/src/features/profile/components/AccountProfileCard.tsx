import { useState } from 'react'
import { CarFront, IdCard, Mail, Phone, RefreshCw, Shield, User } from 'lucide-react'
import { useQueryClient } from '@tanstack/react-query'
import { QUERY_KEYS } from '@/shared/constants'
import { profileApi } from '../api/profile.api'
import type { KycProfile } from '@/types/kyc.types'
import {
  DocumentVerificationRow,
  VerificationStatusIndicator,
  type VerificationDocument,
  type VerificationStatus,
} from './DocumentVerificationRow'

interface AccountProfileCardProps {
  fullName?: string
  email?: string
  emailVerified?: boolean
  phone?: string
  role?: string
  isCustomer: boolean
  kyc?: KycProfile
  kycStatus?: string
}

function getVerificationState(status?: string, verified = false): VerificationStatus {
  const normalizedStatus = status?.trim().toLowerCase()
  if (normalizedStatus === 'rejected') return 'rejected'
  if (verified || normalizedStatus === 'verified') return 'verified'
  return 'pending'
}

function InfoRow({
  icon: Icon,
  label,
  value,
  status,
}: {
  icon: typeof User
  label: string
  value?: string
  status?: VerificationStatus
}) {
  if (!value) return null
  return (
    <div className="flex items-start gap-3 border-b border-border py-2.5 last:border-0">
      <Icon className="mt-0.5 size-4 shrink-0 text-muted-foreground" />
      <div className="min-w-0">
        <div className="flex items-center gap-1.5">
          <p className="text-[11px] text-muted-foreground">{label}</p>
          {status && <VerificationStatusIndicator status={status} />}
        </div>
        <p className="truncate text-sm font-medium text-foreground">{value}</p>
      </div>
    </div>
  )
}

export function AccountProfileCard({
  fullName,
  email,
  emailVerified,
  phone,
  role,
  isCustomer,
  kyc,
  kycStatus,
}: AccountProfileCardProps) {
  const queryClient = useQueryClient()
  const [isRefreshing, setIsRefreshing] = useState(false)
  const [refreshError, setRefreshError] = useState(false)
  const nationalIdDocument = kyc?.documents?.find((document) => document.type === 'CCCD')
  const licenseDocuments = kyc?.documents?.filter((document) => document.type === 'GPLX') ?? []
  const nationalIdState = getVerificationState(
    nationalIdDocument?.verificationStatus,
    kyc?.isIdVerified
  )
  const hasSubmittedVerification =
    isCustomer &&
    kyc &&
    (kycStatus === 'VERIFIED' || kycStatus === 'PENDING' || kycStatus === 'REJECTED')
  const nationalIdRow: VerificationDocument = {
    key: nationalIdDocument?.documentId ?? 'national-id',
    label: 'National ID',
    status: nationalIdState,
    rejectReason: nationalIdDocument?.rejectReason ?? undefined,
    type: 'CCCD',
  }
  const licenseRows: VerificationDocument[] = licenseDocuments.map((document) => ({
    key: document.documentId,
    label:
      document.licenseClass === 'INTERNATIONAL' || document.licenseClass === 'IDP'
        ? 'International license'
        : `${document.licenseClass ?? 'Driver'} license`,
    status: getVerificationState(document.verificationStatus),
    rejectReason: document.rejectReason ?? undefined,
    type: 'GPLX',
    licenseClass: document.licenseClass,
  }))

  const handleResubmit = async (document: VerificationDocument, files: File[]) => {
    await profileApi.resubmitIdentityDocument(
      files,
      document.type,
      document.licenseClass ?? undefined
    )
    await queryClient.invalidateQueries({ queryKey: [QUERY_KEYS.KYC_STATUS] })
  }

  const handleRefresh = async () => {
    setIsRefreshing(true)
    setRefreshError(false)
    try {
      await Promise.all([
        queryClient.refetchQueries(
          { queryKey: [QUERY_KEYS.PROFILE], type: 'active' },
          { throwOnError: true }
        ),
        queryClient.refetchQueries(
          { queryKey: [QUERY_KEYS.KYC_STATUS], type: 'active' },
          { throwOnError: true }
        ),
      ])
    } catch {
      setRefreshError(true)
    } finally {
      setIsRefreshing(false)
    }
  }

  return (
    <div className="mx-4 rounded-2xl border border-border bg-card p-4 space-y-0.5">
      <div className="mb-2 flex items-center justify-between gap-2">
        <p className="m-0 text-[11px] font-semibold uppercase tracking-wider text-muted-foreground">
          Account Profile
        </p>
        <button
          type="button"
          aria-label="Refresh profile"
          title="Refresh profile"
          disabled={isRefreshing}
          onClick={() => void handleRefresh()}
          className="grid size-4 shrink-0 place-items-center rounded-lg text-muted-foreground transition-colors hover:bg-accent hover:text-foreground focus-visible:outline focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-ring disabled:cursor-not-allowed disabled:opacity-50"
        >
          <RefreshCw
            aria-hidden="true"
            className={`size-4 ${isRefreshing ? 'animate-spin' : ''}`}
          />
        </button>
      </div>
      {refreshError && (
        <p role="alert" className="mb-2 text-xs text-destructive">
          Could not refresh the profile. Try again.
        </p>
      )}
      <InfoRow icon={User} label="Full Name" value={fullName} />
      <InfoRow
        icon={Mail}
        label="Email"
        value={email}
        status={getVerificationState(undefined, emailVerified ?? false)}
      />
      <InfoRow icon={Phone} label="Phone" value={phone || 'Not provided'} />
      <InfoRow icon={Shield} label="Role" value={role} />

      {hasSubmittedVerification && kyc && (
        <section className="mt-6">
          <p className="mb-2 text-[11px] font-semibold uppercase tracking-wider text-muted-foreground">
            Documents Verification
          </p>
          <DocumentVerificationRow
            compact
            Icon={IdCard}
            document={nationalIdRow}
            onResubmit={handleResubmit}
          />
          <DocumentVerificationRow
            Icon={CarFront}
            label="Driver License"
            documents={licenseRows}
            onResubmit={handleResubmit}
          />
        </section>
      )}
    </div>
  )
}
