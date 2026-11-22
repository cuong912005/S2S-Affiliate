import type { ApiResponse, PagedResult, Versioned } from '../shared/types/api'
import { unwrapApiResponse } from './apiResponse'
import { managementHttpClient } from './httpClient'

export type ParticipationMode = 'Open' | 'ApprovalRequired'
export type CampaignApplication = Versioned & {
  id: string; campaignId: string; publisherId: string; channelUrl: string; trafficType: string
  termsVersion: number; status: 'Pending' | 'Approved' | 'Rejected' | 'Withdrawn'
  submittedAt: string; reviewedAt?: string | null; reviewedBy?: string | null; reason?: string | null
}
export type CampaignMembership = Versioned & {
  id: string; campaignId: string; publisherId: string; status: 'Active' | 'Suspended' | 'Left'
  termsVersion: number; origin: string; reason?: string | null; createdAt: string
}
export type CampaignParticipation = Versioned & {
  campaignId: string; participationMode: ParticipationMode; termsVersion: number; termsContent: string
  application?: CampaignApplication | null; membership?: CampaignMembership | null
}
export type ParticipationSearch = { campaignId?: string; pageIndex: number; pageSize: number; status?: string }
export const campaignParticipationApi = {
  async terms(id: string, version: number) {
    const r = await managementHttpClient.get<ApiResponse<{ campaignId: string; version: number; content: string }>>(`/api/v1/campaigns/${id}/participation/terms/${version}`)
    return unwrapApiResponse(r.data, 'Không thể tải phiên bản điều khoản.')
  },
  async get(id: string) {
    const r = await managementHttpClient.get<ApiResponse<CampaignParticipation>>(`/api/v1/campaigns/${id}/participation`)
    return unwrapApiResponse(r.data, 'Không thể tải trạng thái tham gia.')
  },
  async applications(request: ParticipationSearch) {
    const r = await managementHttpClient.post<ApiResponse<PagedResult<CampaignApplication>>>('/api/v1/campaign-applications/search', request)
    return unwrapApiResponse(r.data, 'Không thể tải đơn đăng ký.')
  },
  async memberships(request: ParticipationSearch) {
    const r = await managementHttpClient.post<ApiResponse<PagedResult<CampaignMembership>>>('/api/v1/campaign-memberships/search', request)
    return unwrapApiResponse(r.data, 'Không thể tải danh sách đối tác.')
  },
  async command(path: string, request: object) {
    const r = await managementHttpClient.post<ApiResponse<CampaignParticipation>>(`/api/v1/${path}`, request)
    return unwrapApiResponse(r.data, 'Không thể cập nhật trạng thái tham gia.')
  },
  // Giữ phiên bản và khóa chống lặp khi đổi điều khoản để retry không tạo thay đổi lần nữa.
  async configure(id: string, request: Versioned & { participationMode: ParticipationMode; termsContent: string; idempotencyKey: string }) {
    const r = await managementHttpClient.put<ApiResponse<CampaignParticipation>>(`/api/v1/campaigns/${id}/participation`, request)
    return unwrapApiResponse(r.data, 'Không thể lưu điều khoản và chế độ tham gia.')
  },
}
