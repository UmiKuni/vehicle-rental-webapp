import apiClient from '@/shared/lib/axios'

export interface NotificationDto {
  id: string
  type: string
  subject: string
  content: string
  isRead: boolean
  readAt: string | null
  createdAt: string
  sentAt: string | null
}

interface PagedNotifications {
  items: NotificationDto[]
  totalCount: number
  page: number
  pageSize: number
  totalPages: number
}

export async function getAllNotifications(): Promise<NotificationDto[]> {
  const pageSize = 100
  const firstPage = await apiClient.get<PagedNotifications>('/notifications', {
    params: { page: 1, pageSize },
  })
  const items = [...firstPage.data.items]

  for (let page = 2; page <= firstPage.data.totalPages; page += 1) {
    const { data } = await apiClient.get<PagedNotifications>('/notifications', {
      params: { page, pageSize },
    })
    items.push(...data.items)
  }

  return items
}

export async function markNotificationRead(id: string): Promise<void> {
  await apiClient.put(`/notifications/${encodeURIComponent(id)}/read`)
}

export async function markAllNotificationsRead(): Promise<void> {
  await apiClient.put('/notifications/read-all')
}
