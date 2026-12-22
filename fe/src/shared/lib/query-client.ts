import { QueryClient } from '@tanstack/react-query'
import type { AxiosError } from 'axios'
import type { ApiError } from '@/types/api.types'

export const queryClient = new QueryClient({
  defaultOptions: {
    queries: {
      staleTime: 5 * 60 * 1000, // 5 minutes
      retry: (failureCount, error) => {
        const axiosError = error as AxiosError<ApiError>
        // Don't retry on 4xx client errors
        if (axiosError.response?.status && axiosError.response.status < 500) {
          return false
        }
        return failureCount < 2
      },
    },
    mutations: {
      retry: false,
    },
  },
})

/** Extract a user-friendly error message from an API error */
export function getErrorMessage(error: unknown): string {
  const axiosError = error as AxiosError<ApiError>
  const problem = axiosError.response?.data as (ApiError & { detail?: string; title?: string }) | undefined
  const errorCode = (problem as { errorCode?: string } | undefined)?.errorCode
  const mapped: Record<string, string> = {
    'storage.invalid_file_signature': 'The file content does not match its format or may be damaged. Choose a valid JPG, PNG, WEBP or PDF file; renaming HEIC to JPG does not convert it.',
    'storage.private_transform_not_supported': 'This private file cannot be resized. Open the original file link returned by the API.',
    'concurrency.conflict': 'This item changed in another session. Refresh the latest data and try again.',
    'pricing.concurrent_modification': 'Pricing changed in another session. Refresh and try again.',
    'domain.error': 'The request could not be completed because it violates a business rule.',
  }
  if (errorCode && mapped[errorCode]) return mapped[errorCode]
  if (errorCode === 'rate_limit.exceeded') {
    const retryAfter = axiosError.response?.headers?.['retry-after']
    const seconds = typeof retryAfter === 'string'
      ? Number.isFinite(Number(retryAfter))
        ? Math.max(1, Math.ceil(Number(retryAfter)))
        : Math.max(1, Math.ceil((Date.parse(retryAfter) - Date.now()) / 1000))
      : undefined
    return seconds ? `Too many requests. Please try again in about ${seconds} seconds.` : 'Too many requests. Please wait a moment and try again.'
  }
  if (axiosError.response?.status === 502 && !problem?.detail && !problem?.title) {
    return 'A payment or file service is temporarily unavailable. Please try again shortly.'
  }
  if (axiosError.response?.status === 500 && !problem?.detail && !problem?.title) {
    return 'Something went wrong on the server. Please try again shortly.'
  }
  return (
    problem?.detail ??
    problem?.message ??
    problem?.title ??
    axiosError.message ??
    'An error occurred. Please try again.'
  )
}

export function getFieldErrors(error: unknown): Record<string, string[]> {
  const axiosError = error as AxiosError<ApiError>
  return axiosError.response?.data?.errors ?? {}
}
