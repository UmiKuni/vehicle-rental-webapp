import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { toast } from 'sonner'
import { QUERY_KEYS } from '@/shared/constants'
import { getErrorMessage } from '@/shared/lib/query-client'
import { ownerOnboardingApi, type SubmitOwnerOnboardingPayload } from '../api/ownerOnboarding.api'

/** Query the current customer's owner onboarding status (1 min staleTime due to 5-min signed URLs). */
export function useOwnerOnboardingStatus(enabled = true) {
  return useQuery({
    queryKey: [QUERY_KEYS.OWNER_ONBOARDING],
    queryFn: ownerOnboardingApi.getStatus,
    staleTime: 60 * 1000,
    enabled,
  })
}

/** Submit or resubmit an owner onboarding application and invalidate cached onboarding state. */
export function useSubmitOwnerOnboarding() {
  const queryClient = useQueryClient()

  return useMutation({
    mutationFn: (payload: SubmitOwnerOnboardingPayload) => ownerOnboardingApi.submit(payload),
    onSuccess: async (status) => {
      queryClient.setQueryData([QUERY_KEYS.OWNER_ONBOARDING], status)
      await queryClient.invalidateQueries({ queryKey: [QUERY_KEYS.OWNER_ONBOARDING] })
      toast.success('Owner application submitted for review.')
    },
    onError: (error) => {
      toast.error(getErrorMessage(error))
    },
  })
}
