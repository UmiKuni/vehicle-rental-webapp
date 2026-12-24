import { isAxiosError } from 'axios'
import apiClient from '@/shared/lib/axios'

export type OwnerApprovalStatus = 'Pending' | 'Approved' | 'Rejected'

export interface OwnerOnboardingDocument {
  storageKey: string
  accessUrl: string
}

export interface OwnerOnboardingStatus {
  userId: string
  taxCode: string
  approvalStatus: OwnerApprovalStatus
  rejectReason: string | null
  documents: OwnerOnboardingDocument[]
}

export interface SubmitOwnerOnboardingPayload {
  taxCode: string
  files: File[]
}

export const ownerOnboardingApi = {
  /** Fetch the current user's owner onboarding application, or null when not yet submitted. */
  getStatus: async (): Promise<OwnerOnboardingStatus | null> => {
    try {
      const { data } = await apiClient.get<OwnerOnboardingStatus>('/users/me/owner-onboarding')
      return data
    } catch (error) {
      if (isAxiosError(error) && error.response?.status === 404) {
        return null
      }
      throw error
    }
  },

  /** Submit or resubmit an owner onboarding application (multipart/form-data). */
  submit: async (payload: SubmitOwnerOnboardingPayload): Promise<OwnerOnboardingStatus> => {
    const form = new FormData()
    form.append('taxCode', payload.taxCode.trim())
    for (const file of payload.files) {
      form.append('files', file)
    }
    const { data } = await apiClient.post<OwnerOnboardingStatus>('/users/me/owner-onboarding', form)
    return data
  },
}
