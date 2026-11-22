import { managementHttpClient } from './httpClient'
import { unwrapApiResponse } from './apiResponse'
import type { ApiResponse } from '../shared/types/api'

export type Dispute = { id: string; campaignId: string; conversionId?: string | null; publisherId: string; advertiserId: string; kind: string; orderReference?: string; reason: string; status: string; holdActive: boolean; responseDueAt: string; resolution?: string; resolutionApplicationStatus?: string; rowVersion: string }
export type DisputeDetail = { case: Dispute; messages: Array<{ id: string; body: string; visibility: string; createdAt: string }>; attachments: Array<{ id: string; fileName: string; visibility: string }>; transitions: Array<{ action: string; toStatus: string; createdAt: string }> }
export type DisputeAction = { rowVersion: string; idempotencyKey: string; message?: string; resolution?: string; assigneeId?: string; expectedConversionVersion?: string }
export const disputesApi = {
  async search(status?: string, conversionId?: string, pageIndex = 1) { return unwrapApiResponse((await managementHttpClient.post<ApiResponse<Dispute[]>>('/api/v1/disputes/search', { status, conversionId, pageIndex, pageSize: 30 })).data, 'Không tải được khiếu nại.') },
  async get(id: string) { return unwrapApiResponse((await managementHttpClient.get<ApiResponse<DisputeDetail>>(`/api/v1/disputes/${id}`)).data, 'Không tải được vụ việc.') },
  async create(body: { campaignId: string; conversionId?: string; orderReference?: string; reason: string; message: string; idempotencyKey: string }) { return unwrapApiResponse((await managementHttpClient.post<ApiResponse<Dispute>>('/api/v1/disputes', body)).data, 'Không gửi được khiếu nại.') },
  async message(id: string, body: { rowVersion: string; idempotencyKey: string; body: string; visibility: string }) { return unwrapApiResponse((await managementHttpClient.post<ApiResponse<Dispute>>(`/api/v1/disputes/${id}/messages`, body)).data, 'Không gửi được phản hồi.') },
  // Mang phiên bản và khóa chống lặp để quyết định vẫn an toàn khi mạng làm mất phản hồi.
  async act(id: string, action: 'assign' | 'escalate' | 'resolve' | 'withdraw', body: DisputeAction) { return unwrapApiResponse((await managementHttpClient.post<ApiResponse<Dispute>>(`/api/v1/disputes/${id}/${action}`, body)).data, 'Không lưu được quyết định.') },
  async upload(id: string, file: File, rowVersion: string, visibility: string) { const form = new FormData(); form.append('file', file); form.append('rowVersion', rowVersion); form.append('visibility', visibility); return unwrapApiResponse((await managementHttpClient.post<ApiResponse<unknown>>(`/api/v1/disputes/${id}/attachments`, form, { headers: { 'Content-Type': 'multipart/form-data' } })).data, 'Không tải lên được chứng cứ.') },
  async download(id: string, attachmentId: string) { return (await managementHttpClient.get<Blob>(`/api/v1/disputes/${id}/attachments/${attachmentId}/download`, { responseType: 'blob' })).data },
}
