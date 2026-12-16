import { useState } from 'react'
import type { LucideIcon } from 'lucide-react'
import { cn } from '@/shared/utils'
import { DocumentResubmissionDialog } from './DocumentResubmissionDialog'

export type VerificationStatus = 'verified' | 'rejected' | 'pending'
export type VerificationDocumentType = 'CCCD' | 'GPLX'

export interface VerificationDocument {
  key: string
  label: string
  status: VerificationStatus
  rejectReason?: string
  type: VerificationDocumentType
  licenseClass?: string | null
}

interface CompactRowProps {
  compact: true
  document: VerificationDocument
  Icon?: LucideIcon
  nested?: boolean
  onResubmit: (document: VerificationDocument, files: File[]) => Promise<void>
}

interface ParentRowProps {
  compact?: false
  label: string
  documents: VerificationDocument[]
  Icon?: LucideIcon
  onResubmit: (document: VerificationDocument, files: File[]) => Promise<void>
}

type DocumentVerificationRowProps = CompactRowProps | ParentRowProps

const verificationStatusLabels: Record<VerificationStatus, string> = {
  verified: 'Verified',
  rejected: 'Rejected',
  pending: 'Pending',
}

const verificationStatusStyles: Record<VerificationStatus, { dot: string; text: string }> = {
  verified: { dot: 'bg-emerald-500', text: 'text-emerald-700 dark:text-emerald-400' },
  rejected: { dot: 'bg-red-500', text: 'text-red-700 dark:text-red-400' },
  pending: { dot: 'bg-amber-400', text: 'text-amber-700 dark:text-amber-300' },
}

function VerificationStatusDot({ status }: { status: VerificationStatus }) {
  return (
    <span
      aria-hidden="true"
      className={cn('size-2 shrink-0 rounded-full', verificationStatusStyles[status].dot)}
    />
  )
}

export function VerificationStatusIndicator({ status }: { status: VerificationStatus }) {
  return (
    <span
      className={cn(
        'inline-flex shrink-0 items-center gap-1.5 text-[10px] font-medium',
        verificationStatusStyles[status].text
      )}
    >
      <VerificationStatusDot status={status} />
      {verificationStatusLabels[status]}
    </span>
  )
}

function getGroupStatus(documents: VerificationDocument[]) {
  const verifiedCount = documents.filter((document) => document.status === 'verified').length
  if (documents.some((document) => document.status === 'rejected')) {
    return { status: 'rejected' as const, message: 'Rejected' }
  }
  if (documents.length > 0 && verifiedCount === documents.length) {
    return { status: 'verified' as const, message: 'Verified' }
  }
  return {
    status: 'pending' as const,
    message: `Reviewing ${verifiedCount}/${documents.length}`,
  }
}

function CompactDocumentRow({ document, Icon, nested = false, onResubmit }: CompactRowProps) {
  const [dialogOpen, setDialogOpen] = useState(false)
  const { status, label } = document

  return (
    <>
      <div
        className={cn(
          'flex h-10 items-center justify-between gap-3 border-b border-border last:border-0',
          nested && 'h-9'
        )}
      >
        <div className="flex min-w-0 items-center gap-2">
          <VerificationStatusDot status={status} />
          {Icon && <Icon aria-hidden="true" className="size-4 shrink-0 text-muted-foreground" />}
          <p
            className={cn(
              'min-w-0 truncate font-medium text-foreground',
              nested ? 'text-xs' : 'text-sm'
            )}
          >
            {label}
          </p>
        </div>
        {status === 'rejected' ? (
          <button
            type="button"
            onClick={() => setDialogOpen(true)}
            className="h-5 shrink-0 rounded-md border border-[#1a8a9d] px-1 text-[10px] font-semibold text-[#1a8a9d] hover:bg-[#1a8a9d]/10 focus-visible:outline focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-[#1a8a9d] dark:border-[#48b7c5] dark:text-[#48b7c5] dark:hover:bg-[#48b7c5]/10 shadow-sm"
          >
            Re-submit
          </button>
        ) : (
          <span
            className={cn(
              'shrink-0 text-[10px] font-medium',
              verificationStatusStyles[status].text
            )}
          >
            {verificationStatusLabels[status]}
          </span>
        )}
      </div>
      {status === 'rejected' && (
        <DocumentResubmissionDialog
          open={dialogOpen}
          onOpenChange={setDialogOpen}
          documentLabel={label}
          rejectReason={document.rejectReason}
          onSubmit={(files) => onResubmit(document, files)}
        />
      )}
    </>
  )
}

export function DocumentVerificationRow(props: DocumentVerificationRowProps) {
  if (props.compact) {
    return <CompactDocumentRow {...props} />
  }

  const { label, documents, Icon, onResubmit } = props
  const groupStatus = getGroupStatus(documents)

  return (
    <section>
      <div className="flex h-10 items-center justify-between gap-3 border-b border-border">
        <div className="flex min-w-0 items-center gap-2">
          <VerificationStatusDot status={groupStatus.status} />
          {Icon && <Icon aria-hidden="true" className="size-4 shrink-0 text-muted-foreground" />}
          <p className="truncate text-sm font-medium text-foreground">{label}</p>
        </div>
        <span
          className={cn(
            'shrink-0 text-[10px] font-medium',
            verificationStatusStyles[groupStatus.status].text
          )}
        >
          {groupStatus.message}
        </span>
      </div>
      <div className="ml-3 pl-3">
        {documents.length > 0 ? (
          documents.map((document) => (
            <DocumentVerificationRow
              key={document.key}
              compact
              nested
              document={document}
              onResubmit={onResubmit}
            />
          ))
        ) : (
          <p className="py-2 text-xs text-muted-foreground">No driver license submitted yet.</p>
        )}
      </div>
    </section>
  )
}
