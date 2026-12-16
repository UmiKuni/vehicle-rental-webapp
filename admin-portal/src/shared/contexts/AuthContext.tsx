import { createContext, useContext } from 'react'
import type { Identity } from '@/api'

const AuthContext = createContext<{ user: Identity } | null>(null)

export const AuthProvider = AuthContext.Provider

export function useAuth() {
  const value = useContext(AuthContext)
  if (!value) throw new Error('useAuth must be used inside the admin workspace.')
  return value
}
