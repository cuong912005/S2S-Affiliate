import type { ApiResponse, PagedResult, QueryFilter } from '../shared/types/api'
import { unwrapApiResponse } from './apiResponse'
import { managementHttpClient } from './httpClient'

export type AuditLogView = { id: string; actorId?: string | null; actorRole: string; action: string
  objectType: string; objectId: string; correlationId?: string | null; createdAt: string }
export type AuditLogDetailView = { log: AuditLogView; before?: Record<string, unknown> | null
  after?: Record<string, unknown> | null; payloadIsRedacted: boolean }
export const auditLogsApi = {
  async search(filter: QueryFilter) {
    const response = await managementHttpClient.post<ApiResponse<PagedResult<AuditLogView>>>('/api/v1/audit-logs/search', filter)
    return unwrapApiResponse(response.data, 'Không thể tải nhật ký thao tác.')
  },
  // Chỉ tải snapshot khi mở chi tiết để danh sách audit không phải mang payload lớn.
  async getById(id: string) {
    const response = await managementHttpClient.get<ApiResponse<AuditLogDetailView>>(`/api/v1/audit-logs/${id}`)
    return unwrapApiResponse(response.data, 'Không thể tải chi tiết nhật ký.')
  },
}
