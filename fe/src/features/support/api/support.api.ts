import apiClient from '@/shared/lib/axios'

export type TicketStatus = 'Open' | 'InProgress' | 'Resolved'

export interface SupportMessage {
  messageId: string
  senderId: string
  content: string
  attachmentKey?: string | null
  createdAt: string
}

export interface SupportTicket {
  ticketId: string
  bookingId: string
  reporterId: string
  status: TicketStatus
  depositToCustomerPercent?: number | null
  resolutionNote?: string | null
  resolvedBy?: string | null
  resolvedAt?: string | null
  createdAt: string
  updatedAt: string
  messages: SupportMessage[]
}

interface SupportPage<T> {
  items: T[]
  totalCount: number
  page: number
  pageSize: number
  totalPages: number
}

export interface SupportBooking {
  id: string
  vehicleModel: string
  vehiclePlate: string
  startTime: string
  endTime: string
  status: string
}
interface SupportEvidenceUpload { storageKey: string; accessUrl: string }

export const supportApi = {
  async getTickets(): Promise<SupportTicket[]> {
    const pageSize = 100
    const firstPage = await apiClient.get<SupportPage<SupportTicket>>('/support/tickets', { params: { page: 1, pageSize } })
    const items = [...firstPage.data.items]
    for (let page = 2; page <= firstPage.data.totalPages; page += 1) {
      const { data } = await apiClient.get<SupportPage<SupportTicket>>('/support/tickets', { params: { page, pageSize } })
      items.push(...data.items)
    }
    return items
  },
  async getTicket(ticketId: string): Promise<SupportTicket> {
    return (await apiClient.get<SupportTicket>(`/support/tickets/${encodeURIComponent(ticketId)}`)).data
  },
  async uploadEvidence(file: File): Promise<SupportEvidenceUpload> {
    const form = new FormData()
    form.append('file', file)
    return (await apiClient.post<SupportEvidenceUpload>('/support/evidence', form)).data
  },
  async getEvidenceUrl(ticketId: string, messageId: string): Promise<string> {
    return (await apiClient.get<SupportEvidenceUpload>(`/support/tickets/${encodeURIComponent(ticketId)}/messages/${encodeURIComponent(messageId)}/evidence`)).data.accessUrl
  },
  async openTicket(bookingId: string, message: string, attachmentKey?: string): Promise<SupportTicket> {
    return (await apiClient.post<SupportTicket>('/support/tickets', { bookingId, message: message.trim(), attachmentKey: attachmentKey ?? null })).data
  },
  async addMessage(ticketId: string, content: string, attachmentKey?: string): Promise<SupportTicket> {
    return (await apiClient.post<SupportTicket>(`/support/tickets/${encodeURIComponent(ticketId)}/messages`, { content: content.trim(), attachmentKey: attachmentKey ?? null })).data
  },
  async getBookings(isOwner: boolean): Promise<SupportBooking[]> {
    const endpoint = isOwner ? '/bookings/owner' : '/bookings/me'
    const pageSize = 100
    const firstPage = await apiClient.get<SupportPage<SupportBooking>>(endpoint, { params: { page: 1, pageSize } })
    const items = [...firstPage.data.items]
    for (let page = 2; page <= firstPage.data.totalPages; page += 1) {
      const { data } = await apiClient.get<SupportPage<SupportBooking>>(endpoint, { params: { page, pageSize } })
      items.push(...data.items)
    }
    return items
  },
}
