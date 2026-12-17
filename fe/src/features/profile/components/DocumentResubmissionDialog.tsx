import { useState } from 'react'
import { Upload } from 'lucide-react'
import { getErrorMessage } from '@/shared/lib/query-client'
import { Dialog, DialogContent, DialogTitle } from '@/shared/components/ui/Dialog'

interface DocumentResubmissionDialogProps {
  open: boolean
  onOpenChange: (open: boolean) => void
  documentLabel: string
  rejectReason?: string
  onSubmit: (files: File[]) => Promise<void>
}

const imageTypes = ['image/jpeg', 'image/jpg', 'image/png', 'image/webp']

function fileError(file: File, allowPdf: boolean) {
  const type = file.type.toLowerCase()
  if (!imageTypes.includes(type) && !(allowPdf && type === 'application/pdf')) {
    return 'Choose a JPG, PNG, WEBP image or a combined PDF.'
  }
  if (file.size > 10 * 1024 * 1024) return 'Each file must be 10 MB or smaller.'
  return ''
}

export function DocumentResubmissionDialog({
  open,
  onOpenChange,
  documentLabel,
  rejectReason,
  onSubmit,
}: DocumentResubmissionDialogProps) {
  const [frontFile, setFrontFile] = useState<File>()
  const [backFile, setBackFile] = useState<File>()
  const [error, setError] = useState('')
  const [isSubmitting, setIsSubmitting] = useState(false)

  const closeDialog = (nextOpen: boolean) => {
    onOpenChange(nextOpen)
    if (!nextOpen) {
      setFrontFile(undefined)
      setBackFile(undefined)
      setError('')
    }
  }

  const selectFile = (file: File, side: 'front' | 'back') => {
    const problem = fileError(file, side === 'front')
    if (problem) {
      if (side === 'front') {
        setFrontFile(undefined)
        setBackFile(undefined)
      } else {
        setBackFile(undefined)
      }
      setError(problem)
      return
    }
    if (side === 'back' && frontFile?.type.toLowerCase() === 'application/pdf') {
      setError('The combined PDF already contains both sides.')
      return
    }
    if (side === 'front') {
      setFrontFile(file)
      if (file.type.toLowerCase() === 'application/pdf') setBackFile(undefined)
    } else {
      setBackFile(file)
    }
    setError('')
  }

  const handleSubmit = async (event: React.FormEvent<HTMLFormElement>) => {
    event.preventDefault()
    if (!frontFile || (frontFile.type.toLowerCase() !== 'application/pdf' && !backFile)) {
      setError('Upload one combined PDF or both sides as images.')
      return
    }

    setIsSubmitting(true)
    setError('')
    try {
      await onSubmit(backFile ? [frontFile, backFile] : [frontFile])
      closeDialog(false)
    } catch (submitError) {
      setError(getErrorMessage(submitError))
    } finally {
      setIsSubmitting(false)
    }
  }

  return (
    <Dialog open={open} onOpenChange={closeDialog}>
      <DialogContent className="max-h-[85dvh] w-[calc(100%-2rem)] max-w-md overflow-y-auto p-5 sm:p-6">
        <DialogTitle className="pr-10">Re-submit {documentLabel}</DialogTitle>
        <div className="mt-4 rounded-lg bg-red-50 p-3 dark:bg-red-950/30">
          <p className="text-xs font-semibold text-red-800 dark:text-red-300">Rejection reason</p>
          <p className="mt-1 whitespace-pre-wrap text-sm text-red-700 dark:text-red-400">
            {rejectReason || 'No rejection reason was provided.'}
          </p>
        </div>
        <form onSubmit={(event) => void handleSubmit(event)} className="mt-4 space-y-4">
          <div className="space-y-2">
            <label className="flex min-h-12 cursor-pointer items-center gap-3 rounded-lg border border-border px-3 text-sm text-foreground hover:bg-muted/40 focus-within:outline focus-within:outline-2 focus-within:outline-offset-2 focus-within:outline-[#1a8a9d]">
              <Upload size={18} className="shrink-0 text-[#1a8a9d]" aria-hidden="true" />
              <span className="min-w-0 flex-1 truncate">
                {frontFile?.name ?? 'Front image or combined PDF'}
              </span>
              <input
                type="file"
                accept="image/jpeg,image/png,image/webp,application/pdf"
                className="sr-only"
                onChange={(event) => {
                  const file = event.target.files?.[0]
                  if (file) selectFile(file, 'front')
                  event.target.value = ''
                }}
              />
            </label>
            {frontFile?.type.toLowerCase() !== 'application/pdf' && (
              <label className="flex min-h-12 cursor-pointer items-center gap-3 rounded-lg border border-border px-3 text-sm text-foreground hover:bg-muted/40 focus-within:outline focus-within:outline-2 focus-within:outline-offset-2 focus-within:outline-[#1a8a9d]">
                <Upload size={18} className="shrink-0 text-[#1a8a9d]" aria-hidden="true" />
                <span className="min-w-0 flex-1 truncate">{backFile?.name ?? 'Back image'}</span>
                <input
                  type="file"
                  accept="image/jpeg,image/png,image/webp"
                  className="sr-only"
                  onChange={(event) => {
                    const file = event.target.files?.[0]
                    if (file) selectFile(file, 'back')
                    event.target.value = ''
                  }}
                />
              </label>
            )}
            <p className="text-xs leading-5 text-muted-foreground">
              Upload both sides as images or one PDF containing both sides. Each file must be 10 MB
              or smaller.
            </p>
          </div>
          {error && (
            <p role="alert" className="rounded-lg bg-destructive/10 p-3 text-sm text-destructive">
              {error}
            </p>
          )}
          <div className="flex justify-end gap-2">
            <button
              type="button"
              onClick={() => closeDialog(false)}
              disabled={isSubmitting}
              className="min-h-10 rounded-lg border border-border px-4 text-sm font-semibold text-foreground hover:bg-muted disabled:opacity-50"
            >
              Cancel
            </button>
            <button
              type="submit"
              disabled={isSubmitting}
              className="min-h-10 rounded-lg bg-[#1a8a9d] px-4 text-sm font-semibold text-white hover:bg-[#147485] disabled:cursor-not-allowed disabled:opacity-50"
            >
              {isSubmitting ? 'Submitting…' : 'Submit'}
            </button>
          </div>
        </form>
      </DialogContent>
    </Dialog>
  )
}
