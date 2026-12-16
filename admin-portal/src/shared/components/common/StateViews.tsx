import { AlertCircle, RefreshCw } from 'lucide-react'

export function ErrorState({ message = 'An error occurred. Please try again.', onRetry }: { message?: string; onRetry?: () => void }) {
  return <div className="flex flex-col items-center justify-center gap-3 py-16 text-center"><AlertCircle className="size-8 text-destructive" /><div><p className="font-semibold">Could not load data</p><p className="mt-1 text-sm text-muted-foreground">{message}</p></div>{onRetry && <button onClick={onRetry} className="button secondary"><RefreshCw size={15} />Try again</button>}</div>
}
