import { useRef, useState } from 'react'
import { useNavigate } from 'react-router-dom'
import { useQueryClient } from '@tanstack/react-query'
import {
  AlertCircle,
  ArrowLeft,
  CarFront,
  CheckCircle2,
  Clock3,
  ExternalLink,
  FileText,
  RefreshCw,
  Trash2,
  Upload,
} from 'lucide-react'
import { toast } from 'sonner'
import { authApi } from '@/features/auth/api/auth.api'
import { QUERY_KEYS, ROUTES } from '@/shared/constants'
import { useAuth } from '@/shared/contexts/AuthContext'
import { getErrorMessage } from '@/shared/lib/query-client'
import { resolvePrivateStorageUrl } from '@/shared/lib/storage-url'
import { useOwnerOnboardingStatus, useSubmitOwnerOnboarding } from '../hooks/useOwnerOnboarding'

const MAX_FILES = 5
const MAX_FILE_SIZE = 10 * 1024 * 1024
const ACCEPTED_TYPES = new Set(['image/jpeg', 'image/jpg', 'image/png', 'image/webp', 'application/pdf'])

function formatBytes(bytes: number) {
  return bytes < 1024 * 1024
    ? `${Math.max(1, Math.round(bytes / 1024))} KB`
    : `${(bytes / (1024 * 1024)).toFixed(1)} MB`
}

export default function OwnerOnboardingPage() {
  const navigate = useNavigate()
  const queryClient = useQueryClient()
  const { user, updateUser } = useAuth()
  const fileInputRef = useRef<HTMLInputElement>(null)
  const { data: status, isPending, isError, refetch, isFetching } = useOwnerOnboardingStatus(user?.role === 'CUSTOMER')
  const submitMutation = useSubmitOwnerOnboarding()

  const [taxCodeOverride, setTaxCodeOverride] = useState<string | null>(null)
  const [files, setFiles] = useState<File[]>([])
  const [validationError, setValidationError] = useState('')
  const [activating, setActivating] = useState(false)

  const taxCode = taxCodeOverride ?? status?.taxCode ?? ''

  if (user?.role === 'OWNER') {
    return (
      <main className="mx-auto w-full max-w-md space-y-5 px-4 pt-6 pb-28">
        <div className="rounded-2xl border border-emerald-200 bg-emerald-50 p-5 text-center dark:border-emerald-800 dark:bg-emerald-950/30">
          <CheckCircle2 className="mx-auto size-10 text-emerald-600" />
          <h1 className="mt-3 text-lg font-bold text-foreground">You are already an Owner</h1>
          <p className="mt-1 text-xs leading-5 text-muted-foreground">Manage your fleet and booking requests in the Owner workspace.</p>
          <button type="button" onClick={() => navigate(ROUTES.OWNER_DASHBOARD)} className="mt-4 min-h-11 w-full rounded-xl bg-[#1a8a9d] px-4 text-sm font-bold text-white hover:bg-[#147485]">
            Go to Owner workspace
          </button>
        </div>
      </main>
    )
  }

  const handleSelectFiles = (selected: FileList | null) => {
    if (!selected?.length) return
    const next = [...files]
    for (const file of Array.from(selected)) {
      if (next.length >= MAX_FILES) {
        setValidationError(`You can attach at most ${MAX_FILES} business documents.`)
        break
      }
      if (!ACCEPTED_TYPES.has(file.type.toLowerCase())) {
        setValidationError(`"${file.name}" is unsupported. Choose JPG, PNG, WEBP, or PDF files.`)
        continue
      }
      if (file.size > MAX_FILE_SIZE) {
        setValidationError(`"${file.name}" exceeds the 10 MB size limit.`)
        continue
      }
      if (!next.some((item) => item.name === file.name && item.size === file.size)) {
        next.push(file)
      }
    }
    setFiles(next)
  }

  const handleSubmit = async (event: React.FormEvent) => {
    event.preventDefault()
    const trimmedTax = taxCode.trim()
    if (!trimmedTax) return setValidationError('Tax code is required.')
    if (trimmedTax.length > 64) return setValidationError('Tax code must not exceed 64 characters.')
    if (files.length > MAX_FILES) return setValidationError(`Attach at most ${MAX_FILES} documents.`)
    setValidationError('')
    await submitMutation.mutateAsync({ taxCode: trimmedTax, files })
    setFiles([])
    setTaxCodeOverride(null)
  }

  const handleActivateOwner = async () => {
    setActivating(true)
    try {
      const me = await authApi.getMe()
      updateUser(me)
      await queryClient.invalidateQueries({ queryKey: [QUERY_KEYS.PROFILE] })
      if (me.role === 'OWNER') navigate(ROUTES.OWNER_DASHBOARD)
      else toast.info('Your role update is still syncing. Refresh again in a moment.')
    } catch (error) {
      toast.error(getErrorMessage(error))
    } finally {
      setActivating(false)
    }
  }

  const showForm = !status || status.approvalStatus === 'Rejected'

  return (
    <main className="mx-auto w-full max-w-md space-y-5 px-4 pt-5 pb-28">
      <div className="flex items-center justify-between gap-2">
        <button type="button" onClick={() => navigate(ROUTES.PROFILE)} className="inline-flex min-h-11 items-center gap-2 text-xs font-semibold text-muted-foreground hover:text-foreground">
          <ArrowLeft size={16} /> Back to Profile
        </button>
        {status && (
          <button type="button" disabled={isFetching} onClick={() => void refetch()} className="inline-flex min-h-11 items-center gap-1.5 rounded-lg px-2.5 text-xs font-semibold text-[#1a8a9d] hover:bg-accent disabled:opacity-50">
            <RefreshCw size={14} className={isFetching ? 'animate-spin' : ''} /> Refresh
          </button>
        )}
      </div>

      <div className="flex items-start gap-3">
        <div className="flex size-11 shrink-0 items-center justify-center rounded-xl bg-[#1a8a9d]/10 text-[#1a8a9d]">
          <CarFront size={22} />
        </div>
        <div className="min-w-0">
          <h1 className="text-xl font-bold text-foreground">Become a Vehicle Owner</h1>
          <p className="mt-1 text-xs leading-5 text-muted-foreground">Submit your tax code and optional business documents (JPG, PNG, WEBP, or PDF) for administrator review.</p>
        </div>
      </div>

      {isPending ? (
        <div className="space-y-3 animate-pulse">
          <div className="h-24 rounded-2xl bg-muted" />
          <div className="h-44 rounded-2xl bg-muted" />
        </div>
      ) : isError ? (
        <div role="alert" className="rounded-2xl border border-destructive/30 bg-destructive/10 p-4 text-sm text-destructive">
          <p className="font-semibold">Could not load your owner application status.</p>
          <button type="button" onClick={() => void refetch()} className="mt-2 min-h-11 font-bold underline">Try again</button>
        </div>
      ) : (
        <>
          {status?.approvalStatus === 'Approved' && (
            <section className="rounded-2xl border border-emerald-200 bg-emerald-50 p-5 dark:border-emerald-800 dark:bg-emerald-950/30">
              <div className="flex items-center gap-2 text-emerald-800 dark:text-emerald-200">
                <CheckCircle2 className="size-5 shrink-0" />
                <h2 className="text-base font-bold">Application Approved</h2>
              </div>
              <p className="mt-2 text-xs leading-5 text-emerald-800 dark:text-emerald-300">Tax code: <span className="font-mono font-bold">{status.taxCode}</span>. Activate your Owner session to start adding vehicles.</p>
              <button type="button" disabled={activating} onClick={() => void handleActivateOwner()} className="mt-4 min-h-11 w-full rounded-xl bg-emerald-700 px-4 text-sm font-bold text-white hover:bg-emerald-800 disabled:opacity-50">
                {activating ? 'Activating Owner workspace…' : 'Open Owner workspace'}
              </button>
            </section>
          )}

          {status?.approvalStatus === 'Pending' && (
            <section className="space-y-4 rounded-2xl border border-amber-200 bg-amber-50/70 p-4 dark:border-amber-800 dark:bg-amber-950/25">
              <div className="flex items-center gap-2 text-amber-900 dark:text-amber-200">
                <Clock3 className="size-5 shrink-0" />
                <h2 className="text-sm font-bold">Waiting for Admin Review</h2>
              </div>
              <p className="text-xs leading-5 text-amber-800 dark:text-amber-300">Submitted tax code: <span className="font-mono font-bold">{status.taxCode}</span>. Links expire after 5 minutes; tap Refresh above for fresh links.</p>
              {status.documents.length > 0 ? (
                <ul className="space-y-2">
                  {status.documents.map((doc, idx) => (
                    <li key={doc.storageKey}>
                      <a href={resolvePrivateStorageUrl(doc.accessUrl)} target="_blank" rel="noreferrer" className="flex min-h-11 items-center justify-between gap-2 rounded-xl border border-amber-200 bg-white px-3 text-xs font-semibold text-foreground hover:bg-accent dark:border-amber-800 dark:bg-zinc-900">
                        <span className="flex min-w-0 items-center gap-2 truncate"><FileText size={15} className="shrink-0 text-[#1a8a9d]" />Document {idx + 1}</span>
                        <ExternalLink size={14} className="shrink-0 text-muted-foreground" />
                      </a>
                    </li>
                  ))}
                </ul>
              ) : (
                <p className="text-xs text-amber-800/80 dark:text-amber-300/80">Submitted without attached business documents.</p>
              )}
            </section>
          )}

          {status?.approvalStatus === 'Rejected' && (
            <section role="alert" className="space-y-2 rounded-2xl border border-rose-200 bg-rose-50 p-4 dark:border-rose-800 dark:bg-rose-950/30">
              <div className="flex items-center gap-2 text-rose-900 dark:text-rose-200">
                <AlertCircle className="size-5 shrink-0" />
                <h2 className="text-sm font-bold">Application Rejected</h2>
              </div>
              <p className="text-xs leading-5 text-rose-800 dark:text-rose-300">{status.rejectReason || 'Please review your information and resubmit.'}</p>
              <p className="text-[11px] text-rose-700/80 dark:text-rose-300/80">Resubmitting replaces any previously uploaded business documents.</p>
            </section>
          )}

          {showForm && (
            <form onSubmit={(e) => void handleSubmit(e)} className="space-y-4">
              <label className="block space-y-1.5">
                <span className="text-xs font-semibold text-foreground">Tax code *</span>
                <input
                  required
                  maxLength={64}
                  value={taxCode}
                  onChange={(e) => { setTaxCodeOverride(e.target.value); setValidationError('') }}
                  placeholder="e.g. 0312345678 or personal tax ID"
                  className="h-12 w-full rounded-xl border border-border bg-background px-3 font-mono text-sm outline-none focus:border-[#1a8a9d]"
                />
              </label>

              <div className="space-y-2">
                <div className="flex items-center justify-between gap-2">
                  <span className="text-xs font-semibold text-foreground">Business documents (optional, max {MAX_FILES})</span>
                  <span className="text-[11px] text-muted-foreground">{files.length}/{MAX_FILES}</span>
                </div>
                <button
                  type="button"
                  disabled={files.length >= MAX_FILES || submitMutation.isPending}
                  onClick={() => fileInputRef.current?.click()}
                  className="flex min-h-[104px] w-full flex-col items-center justify-center gap-1.5 rounded-2xl border-2 border-dashed border-border bg-muted/30 px-4 py-4 text-center transition-colors hover:border-[#1a8a9d] hover:bg-[#1a8a9d]/5 disabled:opacity-50"
                >
                  <Upload className="size-5 text-[#1a8a9d]" />
                  <span className="text-xs font-semibold text-foreground">Select JPG, PNG, WEBP, or PDF files</span>
                  <span className="text-[11px] text-muted-foreground">Up to 10 MB each · Stored privately</span>
                </button>
                <input
                  ref={fileInputRef}
                  type="file"
                  multiple
                  accept="image/jpeg,image/jpg,image/png,image/webp,application/pdf"
                  className="hidden"
                  onChange={(e) => { handleSelectFiles(e.target.files); e.target.value = '' }}
                />

                {files.length > 0 && (
                  <ul className="space-y-2">
                    {files.map((file, index) => (
                      <li key={`${file.name}-${file.size}`} className="flex min-h-11 items-center justify-between gap-2 rounded-xl border border-border bg-card px-3 py-2">
                        <div className="flex min-w-0 items-center gap-2">
                          <FileText size={16} className="shrink-0 text-[#1a8a9d]" />
                          <div className="min-w-0">
                            <p className="truncate text-xs font-semibold text-foreground">{file.name}</p>
                            <p className="text-[11px] text-muted-foreground">{formatBytes(file.size)}</p>
                          </div>
                        </div>
                        <button type="button" aria-label={`Remove ${file.name}`} onClick={() => setFiles((prev) => prev.filter((_, i) => i !== index))} className="grid size-11 shrink-0 place-items-center rounded-lg text-destructive hover:bg-destructive/10">
                          <Trash2 size={15} />
                        </button>
                      </li>
                    ))}
                  </ul>
                )}
              </div>

              {validationError && <p role="alert" className="rounded-xl bg-destructive/10 p-3 text-xs text-destructive">{validationError}</p>}

              <button type="submit" disabled={submitMutation.isPending} className="flex min-h-11 w-full items-center justify-center rounded-xl bg-[#1a8a9d] px-4 text-sm font-bold text-white hover:bg-[#147485] disabled:opacity-50">
                {submitMutation.isPending ? 'Submitting application…' : status?.approvalStatus === 'Rejected' ? 'Resubmit application' : 'Submit application'}
              </button>
            </form>
          )}
        </>
      )}
    </main>
  )
}
