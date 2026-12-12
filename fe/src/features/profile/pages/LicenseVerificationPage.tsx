import { useState } from 'react'
import { Link, useLocation, useNavigate } from 'react-router-dom'
import { ArrowLeft, CheckCircle2, FileText, Plus, ShieldCheck, Trash2, Upload } from 'lucide-react'
import { ROUTES } from '@/shared/constants'
import { Dialog, DialogContent, DialogTitle } from '@/shared/components/ui/Dialog'
import type { LicenseClass, KycSubmitPayload } from '@/types/kyc.types'
import { useKycSubmit } from '../hooks/useKycSubmit'
import { getErrorMessage } from '@/shared/lib/query-client'

interface IdentityFiles { idFrontFile?: File; idBackFile?: File }
interface LicenseEntry { licenseClass: LicenseClass; licenseNumber: string; frontImage: File; backImage?: File }
interface LicenseDraft { licenseClass: LicenseClass; licenseNumber: string; frontImage?: File; backImage?: File }

const licenseClasses: LicenseClass[] = ['A1', 'A2', 'A', 'B1', 'B2', 'B', 'C', 'D1', 'D2', 'D', 'E', 'FC', 'INTERNATIONAL']
const imageTypes = ['image/jpeg', 'image/jpg', 'image/png', 'image/webp']

function licenseLabel(value: LicenseClass) {
  return value === 'INTERNATIONAL' ? 'International Driving Permit' : `Class ${value}`
}

function fileError(file: File, allowPdf: boolean) {
  const type = file.type.toLowerCase()
  if (!imageTypes.includes(type) && !(allowPdf && type === 'application/pdf')) return 'Choose a JPG, PNG, WEBP image or a combined PDF.'
  if (file.size > 10 * 1024 * 1024) return 'Each file must be 10 MB or smaller.'
  return ''
}

export default function LicenseVerificationPage() {
  const navigate = useNavigate()
  const location = useLocation()
  const identityFiles = (location.state as IdentityFiles | null) ?? {}
  const [licenses, setLicenses] = useState<LicenseEntry[]>([])
  const [dialogOpen, setDialogOpen] = useState(false)
  const [draft, setDraft] = useState<LicenseDraft>({ licenseClass: 'B2', licenseNumber: '' })
  const [dialogError, setDialogError] = useState('')
  const [error, setError] = useState('')
  const { mutateAsync: submitKyc, isPending, isSuccess } = useKycSubmit()
  const availableClasses = licenseClasses.filter((value) => !licenses.some((license) => license.licenseClass === value))

  const openAddDialog = () => {
    if (availableClasses.length === 0) return
    setDraft({ licenseClass: availableClasses.includes('B2') ? 'B2' : availableClasses[0], licenseNumber: '' })
    setDialogError('')
    setDialogOpen(true)
  }

  const selectFile = (file: File, side: 'frontImage' | 'backImage') => {
    const problem = fileError(file, side === 'frontImage')
    if (problem) return setDialogError(problem)
    if (side === 'backImage' && draft.frontImage?.type.toLowerCase() === 'application/pdf') {
      return setDialogError('The combined PDF already contains both sides.')
    }
    setDraft((current) => ({ ...current, [side]: file, ...(side === 'frontImage' && file.type.toLowerCase() === 'application/pdf' ? { backImage: undefined } : {}) }))
    setDialogError('')
  }

  const addLicense = (event: React.FormEvent<HTMLFormElement>) => {
    event.preventDefault()
    const number = draft.licenseNumber.trim()
    const validNumber = draft.licenseClass === 'INTERNATIONAL'
      ? /^[A-Za-z0-9-]{5,30}$/.test(number)
      : /^\d{12}$/.test(number)
    if (!validNumber) return setDialogError(draft.licenseClass === 'INTERNATIONAL'
      ? 'Enter 5–30 letters, digits, or hyphens for the permit number.'
      : 'Enter the 12-digit license number.')
    if (!draft.frontImage || (draft.frontImage.type.toLowerCase() !== 'application/pdf' && !draft.backImage)) {
      return setDialogError('Add both sides as images, or one PDF containing both sides.')
    }
    if (licenses.some((license) => license.licenseClass === draft.licenseClass)) return setDialogError('This license class has already been added.')
    setLicenses((current) => [...current, {
      licenseClass: draft.licenseClass,
      licenseNumber: number,
      frontImage: draft.frontImage!,
      backImage: draft.backImage,
    }])
    setError('')
    setDialogOpen(false)
  }

  const handleSave = async () => {
    const hasIdentityPdf = identityFiles.idFrontFile?.type.toLowerCase() === 'application/pdf'
    if (!identityFiles.idFrontFile || (!hasIdentityPdf && !identityFiles.idBackFile)) return setError('Start again from the National ID step and upload one PDF or both ID images.')
    if (licenses.length === 0) return setError('Add at least one driver’s license before submitting.')
    let idNumber: string
    try {
      idNumber = (JSON.parse(sessionStorage.getItem('customer-verification-draft') ?? '{}') as { identity?: { idNumber?: string } }).identity?.idNumber ?? ''
    } catch {
      return setError('Could not read your National ID draft. Restart the verification steps.')
    }
    if (!idNumber) return setError('National ID number was not saved. Restart the verification steps.')
    const payload: KycSubmitPayload = {
      step1: { vehicleInterests: [], licenseClass: licenses[0].licenseClass, hasLicense: true },
      licenses,
      step2: { docType: 'CCCD', idNumber, frontImage: identityFiles.idFrontFile, backImage: identityFiles.idBackFile },
      step3: { dateOfBirth: '', address: '', province: '', emergencyContact: '', emergencyPhone: '' },
    }
    setError('')
    try { await submitKyc(payload) }
    catch (submitError) { setError(getErrorMessage(submitError)) }
  }

  if (isSuccess) return (
    <main className="mx-auto flex min-h-[60vh] w-full max-w-md flex-col justify-center space-y-4 px-4 text-center">
      <div className="mx-auto grid size-16 place-items-center rounded-2xl bg-emerald-500/10 text-emerald-600"><CheckCircle2 size={30} aria-hidden="true" /></div>
      <h1 className="text-xl font-bold text-foreground">Documents submitted</h1>
      <p className="text-sm leading-6 text-muted-foreground">Your National ID and {licenses.length} driver’s {licenses.length === 1 ? 'license are' : 'licenses are'} waiting for administrator review. You can check each document’s status from your profile.</p>
      <Link to={ROUTES.PROFILE} className="flex h-11 items-center justify-center rounded-xl bg-[#1a8a9d] text-sm font-bold text-white">Back to profile</Link>
    </main>
  )

  return (
    <main className="mx-auto w-full max-w-md space-y-5 px-4 pb-28 pt-5">
      <button type="button" onClick={() => navigate(ROUTES.VERIFY_IDENTITY)} className="inline-flex min-h-10 items-center gap-2 text-sm font-semibold text-muted-foreground"><ArrowLeft size={16} aria-hidden="true" /> Back to National ID</button>
      <div className="flex items-start gap-3">
        <div className="flex size-11 shrink-0 items-center justify-center rounded-xl bg-[#1a8a9d]/10 text-[#1a8a9d]"><ShieldCheck size={22} aria-hidden="true" /></div>
        <div><h1 className="text-xl font-bold text-foreground">Driver’s licenses</h1><p className="mt-1 text-sm leading-5 text-muted-foreground">Add each license class you want reviewed. You can add more than one before submitting.</p></div>
      </div>

      {licenses.length > 0 && <ul className="divide-y divide-border rounded-xl border border-border bg-card">
        {licenses.map((license) => <li key={license.licenseClass} className="flex items-center gap-3 px-4 py-3">
          <FileText size={19} className="shrink-0 text-[#1a8a9d]" aria-hidden="true" />
          <div className="min-w-0 flex-1"><p className="text-sm font-semibold text-foreground">{licenseLabel(license.licenseClass)}</p><p className="truncate text-xs text-muted-foreground">Number ending {license.licenseNumber.slice(-4)} · {license.backImage ? '2 images' : '1 document'}</p></div>
          <button type="button" onClick={() => setLicenses((current) => current.filter((item) => item.licenseClass !== license.licenseClass))} aria-label={`Remove ${licenseLabel(license.licenseClass)}`} className="grid size-11 shrink-0 place-items-center rounded-lg text-muted-foreground hover:bg-muted hover:text-destructive focus-visible:outline focus-visible:outline-2 focus-visible:outline-[#1a8a9d]"><Trash2 size={17} aria-hidden="true" /></button>
        </li>)}
      </ul>}

      {availableClasses.length > 0 && <div className="flex flex-col items-center justify-center gap-3 rounded-xl border border-dashed border-border bg-muted/20 px-4 py-8 text-center">
        <button type="button" onClick={openAddDialog} aria-label="Add driver's license" className="grid size-16 place-items-center rounded-full bg-[#1a8a9d] text-white transition hover:bg-[#147485] focus-visible:outline focus-visible:outline-2 focus-visible:outline-offset-4 focus-visible:outline-[#1a8a9d]"><Plus size={29} aria-hidden="true" /></button>
        <div><p className="text-sm font-semibold text-foreground">Add driver’s license</p></div>
      </div>}

      {error && <p role="alert" className="rounded-xl bg-destructive/10 p-3 text-sm text-destructive">{error}</p>}
      <button type="button" onClick={() => void handleSave()} disabled={isPending || licenses.length === 0} className="min-h-12 w-full rounded-xl bg-[#1a8a9d] px-4 text-sm font-bold text-white hover:bg-[#147485] focus-visible:outline focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-[#1a8a9d] disabled:cursor-not-allowed disabled:opacity-45">{isPending ? 'Uploading documents…' : licenses.length === 0 ? 'Submit licenses for review' : `Submit ${licenses.length} ${licenses.length === 1 ? 'license' : 'licenses'} for review`}</button>

      <Dialog open={dialogOpen} onOpenChange={setDialogOpen}>
        <DialogContent className="max-h-[85dvh] w-[calc(100%-2rem)] max-w-md overflow-y-auto p-5 sm:p-6">
          <DialogTitle className="pr-10 text-lg">Add driver’s license</DialogTitle>
          <form onSubmit={addLicense} className="mt-5 space-y-4">
            <label className="block space-y-1.5 text-sm font-semibold text-foreground">License class
              <select value={draft.licenseClass} onChange={(event) => setDraft((current) => ({ ...current, licenseClass: event.target.value as LicenseClass, licenseNumber: '' }))} className="h-11 w-full rounded-lg border border-border bg-background px-3 font-normal focus-visible:outline focus-visible:outline-2 focus-visible:outline-[#1a8a9d]">
                {availableClasses.map((value) => <option key={value} value={value}>{licenseLabel(value)}</option>)}
              </select>
            </label>
            <label className="block space-y-1.5 text-sm font-semibold text-foreground">{draft.licenseClass === 'INTERNATIONAL' ? 'Permit number' : 'License number'}
              <input value={draft.licenseNumber} onChange={(event) => setDraft((current) => ({ ...current, licenseNumber: draft.licenseClass === 'INTERNATIONAL' ? event.target.value.replace(/[^A-Za-z0-9-]/g, '') : event.target.value.replace(/\D/g, '') }))} inputMode={draft.licenseClass === 'INTERNATIONAL' ? 'text' : 'numeric'} maxLength={draft.licenseClass === 'INTERNATIONAL' ? 30 : 12} autoComplete="off" placeholder={draft.licenseClass === 'INTERNATIONAL' ? 'Permit number' : '12-digit number'} className="h-11 w-full rounded-lg border border-border bg-background px-3 font-normal focus-visible:outline focus-visible:outline-2 focus-visible:outline-[#1a8a9d]" />
            </label>
            <div className="space-y-2">
              <label className="flex min-h-12 cursor-pointer items-center gap-3 rounded-lg border border-border px-3 text-sm text-foreground hover:bg-muted/40 focus-within:outline focus-within:outline-2 focus-within:outline-offset-2 focus-within:outline-[#1a8a9d]">
                <Upload size={18} className="shrink-0 text-[#1a8a9d]" aria-hidden="true" /><span className="min-w-0 flex-1 truncate">{draft.frontImage?.name ?? 'Front image or combined PDF'}</span>
                <input type="file" accept="image/jpeg,image/png,image/webp,application/pdf" className="sr-only" onChange={(event) => { const file = event.target.files?.[0]; if (file) selectFile(file, 'frontImage'); event.target.value = '' }} />
              </label>
              {draft.frontImage?.type.toLowerCase() !== 'application/pdf' && <label className="flex min-h-12 cursor-pointer items-center gap-3 rounded-lg border border-border px-3 text-sm text-foreground hover:bg-muted/40 focus-within:outline focus-within:outline-2 focus-within:outline-offset-2 focus-within:outline-[#1a8a9d]">
                <Upload size={18} className="shrink-0 text-[#1a8a9d]" aria-hidden="true" /><span className="min-w-0 flex-1 truncate">{draft.backImage?.name ?? 'Back image'}</span>
                <input type="file" accept="image/jpeg,image/png,image/webp" className="sr-only" onChange={(event) => { const file = event.target.files?.[0]; if (file) selectFile(file, 'backImage'); event.target.value = '' }} />
              </label>}
              <p className="text-xs leading-5 text-muted-foreground">JPG, PNG, or WEBP images, or one PDF containing both sides. Maximum 10 MB per file.</p>
            </div>
            {dialogError && <p role="alert" className="rounded-lg bg-destructive/10 p-3 text-xs text-destructive">{dialogError}</p>}
            <button type="submit" className="min-h-11 w-full rounded-lg bg-[#1a8a9d] px-4 text-sm font-bold text-white hover:bg-[#147485] focus-visible:outline focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-[#1a8a9d]">Add license</button>
          </form>
        </DialogContent>
      </Dialog>
    </main>
  )
}
