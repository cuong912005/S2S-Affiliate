import type { ApiResponse } from '../shared/types/api'
import { unwrapApiResponse } from './apiResponse'
import { managementHttpClient } from './httpClient'

export type IntegrationSession = {
  id: string; campaignId: string; campaignCode: string; createdAt: string; expiresAt: string
  revoked: boolean; protocol: string; commissionType: string; commissionValue: number
}
export type IntegrationCreated = { session: IntegrationSession; apiKey: string | null; secret: string | null; replayed: boolean }
export type SandboxClick = { id: string; sessionId: string; clickCode: string; clickedAt: string }
export type SandboxItem = { productId?: string | null; sku?: string | null; name?: string | null; category?: string | null; quantity: number; unitPrice: number; discountAmount?: number; currency?: string | null }
export type SandboxPayload = {
  clickId: string; orderId: string; orderAmount: number; currency: string; status: string; convertedAt: string
  signature: string; timestamp: number; metadataJson: string | null
  conversionTypeId?: string | null; productId?: string | null; productSku?: string | null; productName?: string | null
  quantity?: number; unitPrice?: number | null; items?: SandboxItem[] | null
}
export type SandboxResult = {
  accepted: boolean; orderId: string | null; code: string; commissionAmount: number | null; currency: string | null
  steps: { name: string; passed: boolean; code: string }[]; attemptId: string
}
export type PostbackAttempt = {
  id: string; campaignId: string; sessionId: string | null; environment: string; code: string; accepted: boolean
  correlationId: string; orderReference: string | null; durationMs: number; occurredAt: string
}
export type AttemptPage = { items: PostbackAttempt[]; totalItems: number; pageIndex: number; pageSize: number }

// Giữ API sandbox riêng để dữ liệu thử không đi vào luồng ghi nhận đơn thật.
export const integrationsApi = {
  async create(campaignId: string, idempotencyKey: string) {
    const response = await managementHttpClient.post<ApiResponse<IntegrationCreated>>(`/api/v1/campaigns/${campaignId}/integration-tests`, { idempotencyKey, expiresInMinutes: 60 })
    return unwrapApiResponse(response.data, 'Không thể tạo phiên sandbox.')
  },
  async sessions(campaignId: string) {
    const response = await managementHttpClient.get<ApiResponse<IntegrationSession[]>>(`/api/v1/campaigns/${campaignId}/integration-tests`)
    return unwrapApiResponse(response.data, 'Không thể tải phiên sandbox.')
  },
  async revoke(sessionId: string) {
    const response = await managementHttpClient.post<ApiResponse<null>>(`/api/v1/integration-tests/${sessionId}/revoke`)
    return unwrapApiResponse(response.data, 'Không thể thu hồi phiên sandbox.')
  },
  async click(sessionId: string, idempotencyKey: string) {
    const response = await managementHttpClient.post<ApiResponse<SandboxClick>>(`/api/v1/integration-tests/${sessionId}/clicks`, { idempotencyKey })
    return unwrapApiResponse(response.data, 'Không thể tạo click sandbox.')
  },
  async postback(sessionId: string, apiKey: string, payload: SandboxPayload) {
    const response = await managementHttpClient.post<ApiResponse<SandboxResult>>(`/api/v1/integration-tests/${sessionId}/postbacks`, payload, { headers: { 'X-Sandbox-Api-Key': apiKey } })
    return unwrapApiResponse(response.data, 'Không thể gửi postback sandbox.')
  },
  async attempts(campaignId: string, pageIndex: number, sessionId?: string, code?: string) {
    const response = await managementHttpClient.post<ApiResponse<AttemptPage>>(`/api/v1/campaigns/${campaignId}/postback-attempts/search`, { pageIndex, pageSize: 20, sessionId: sessionId || null, code: code || null })
    return unwrapApiResponse(response.data, 'Không thể tải lịch sử postback.')
  },
}
