import { useCallback, useMemo } from 'react'
import { useLocation, useNavigate } from 'react-router-dom'
import { toast } from 'sonner'
import { authApi } from '../api/auth.api'
import { useAuth } from '@/shared/contexts/AuthContext'
import { ROUTES } from '@/shared/constants'
import { getErrorMessage } from '@/shared/lib/query-client'

export function useGoogleLogin() {
  const { login } = useAuth()
  const location = useLocation()
  const navigate = useNavigate()
  const state = useMemo(() => location.state as { from?: string | { pathname?: string; search?: string; hash?: string; state?: unknown } } | null, [location.state])
  return useCallback(async (idToken: string) => {
    try {
      const { token, user } = await authApi.loginWithGoogle(idToken)
      if (user.role === 'ADMIN') {
        toast.error('Administrator accounts must sign in through the separate Admin Portal.')
        return
      }
      login(user, token.accessToken, token.refreshToken)
      toast.success(`Welcome, ${user.fullName}!`)
      const requested = state?.from
      const path = typeof requested === 'string' ? requested : requested?.pathname
      if (typeof requested === 'object' && requested?.pathname) navigate({ pathname: requested.pathname, search: requested.search, hash: requested.hash }, { replace: true, state: requested.state })
      else navigate(path || (user.role === 'OWNER' ? ROUTES.OWNER_DASHBOARD : ROUTES.PROFILE), { replace: true })
    } catch (error) { toast.error(getErrorMessage(error)) }
  }, [login, navigate, state])
}
