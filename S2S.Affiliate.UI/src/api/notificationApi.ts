import type { ApiResponse } from '../shared/types/api'
import { unwrapApiResponse } from './apiResponse'
import { notificationHttpClient } from './httpClient'

export type NotificationItem = {
  id: string
  eventType: string
  category: string
  severity: 'info' | 'warning' | 'critical'
  title: string
  body: string
  actionUrl?: string | null
  data: Record<string, string | null>
  occurredAt: string
  createdAt: string
  readAt?: string | null
}

export type NotificationPage = {
  items: NotificationItem[]
  nextCursor?: string | null
}

export type NotificationRule = {
  scopeType: 'category' | 'event'
  scopeKey: string
  inAppEnabled: boolean
  realtimeEnabled: boolean
  minimumSeverity: 'info' | 'warning' | 'critical'
  conditions: Record<string, unknown>
  isDefault: boolean
  mandatory: boolean
}

export type NotificationRuleCatalogItem = {
  scopeType: 'category' | 'event'
  scopeKey: string
  displayName: string
  defaultInAppEnabled: boolean
  defaultRealtimeEnabled: boolean
  defaultMinimumSeverity: 'info' | 'warning' | 'critical'
  mandatory: boolean
  supportedConditions: string[]
}

function ensureSuccess(response: ApiResponse<unknown>, fallback: string) {
  if (!response.success) throw new Error(response.message ?? fallback)
}

// Dùng cursor của server để tải thông báo tiếp theo ổn định khi có thông báo mới đến.
export const notificationApi = {
  async getNotifications(params?: { limit?: number; unreadOnly?: boolean; cursor?: string }) {
    const response = await notificationHttpClient.get<ApiResponse<NotificationPage>>('/api/v1/notifications', { params })
    return unwrapApiResponse(response.data, 'Không thể tải thông báo.')
  },
  async getUnreadCount() {
    const response = await notificationHttpClient.get<ApiResponse<{ count: number }>>('/api/v1/notifications/unread-count')
    return unwrapApiResponse(response.data, 'Không thể tải số thông báo chưa đọc.').count
  },
  async markRead(id: string) {
    const response = await notificationHttpClient.patch<ApiResponse<null>>(`/api/v1/notifications/${id}/read`)
    ensureSuccess(response.data, 'Không thể đánh dấu thông báo.')
  },
  async markAllRead() {
    const response = await notificationHttpClient.post<ApiResponse<null>>('/api/v1/notifications/read-all')
    ensureSuccess(response.data, 'Không thể đánh dấu tất cả thông báo.')
  },
  async getRuleCatalog() {
    const response = await notificationHttpClient.get<ApiResponse<NotificationRuleCatalogItem[]>>('/api/v1/notification-rules/catalog')
    return unwrapApiResponse(response.data, 'Không thể tải danh mục quy tắc.')
  },
  async getRules() {
    const response = await notificationHttpClient.get<ApiResponse<NotificationRule[]>>('/api/v1/notification-rules')
    return unwrapApiResponse(response.data, 'Không thể tải quy tắc thông báo.')
  },
  async saveRule(rule: NotificationRule) {
    const response = await notificationHttpClient.put<ApiResponse<null>>(
      `/api/v1/notification-rules/${rule.scopeType}/${encodeURIComponent(rule.scopeKey)}`,
      {
        inAppEnabled: rule.inAppEnabled,
        realtimeEnabled: rule.realtimeEnabled,
        minimumSeverity: rule.minimumSeverity,
        conditions: rule.conditions,
      },
    )
    ensureSuccess(response.data, 'Không thể lưu quy tắc thông báo.')
  },
  async resetRule(rule: Pick<NotificationRule, 'scopeType' | 'scopeKey'>) {
    const response = await notificationHttpClient.delete<ApiResponse<null>>(
      `/api/v1/notification-rules/${rule.scopeType}/${encodeURIComponent(rule.scopeKey)}`,
    )
    ensureSuccess(response.data, 'Không thể khôi phục quy tắc mặc định.')
  },
}
