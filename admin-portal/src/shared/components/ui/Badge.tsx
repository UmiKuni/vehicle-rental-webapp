import type { ReactNode } from 'react'

export function Badge({ children, variant = 'default', dot, className = '' }: {
  children: ReactNode
  variant?: 'default' | 'success' | 'warning' | 'destructive' | 'secondary' | 'outline' | 'neutral'
  dot?: boolean
  className?: string
}) {
  const color = {
    default: 'border-primary/25 bg-primary/10 text-primary',
    success: 'border-emerald-500/25 bg-emerald-500/10 text-emerald-700',
    warning: 'border-amber-500/25 bg-amber-500/10 text-amber-700',
    destructive: 'border-rose-500/25 bg-rose-500/10 text-rose-700',
    secondary: 'border-border bg-secondary text-secondary-foreground',
    outline: 'border-border bg-transparent text-foreground',
    neutral: 'border-border/60 bg-muted/60 text-muted-foreground',
  }[variant]
  return <span className={`inline-flex items-center gap-1.5 rounded-md border px-2 py-0.5 text-[11px] font-medium ${color} ${className}`}>{dot && <span className="size-1.5 shrink-0 rounded-full bg-current" />}{children}</span>
}
