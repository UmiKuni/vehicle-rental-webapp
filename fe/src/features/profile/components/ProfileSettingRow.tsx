import type { ReactNode } from 'react'

interface ProfileSettingRowProps {
  title: string
  description: string
  children: ReactNode
}

export function ProfileSettingRow({ title, description, children }: ProfileSettingRowProps) {
  return (
    <div className="mx-4 flex items-center justify-between gap-3 p-3">
      <div className="min-w-0">
        <p className="m-0 text-sm font-semibold text-foreground">{title}</p>
        <p className="mb-0 mt-1 text-xs text-muted-foreground">{description}</p>
      </div>
      {children}
    </div>
  )
}
