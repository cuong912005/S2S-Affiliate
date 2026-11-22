import type { Versioned, ApiResponse, PagedResult, QueryFilter } from '../shared/types/api'
import { ensureApiSuccess, unwrapApiResponse } from './apiResponse'
import { managementHttpClient } from './httpClient'

export type CampaignStatus = 'Draft' | 'Active' | 'Paused' | 'Ended'
export type CommissionType = 'Percent' | 'FixedAmount'

export type CreateCampaignRequest = {
  name: string
  landingUrl: string
  startDate: string
  endDate?: string | null
  commissionType: CommissionType
  commissionValue: number
}

export type UpdateCampaignRequest = Versioned & {
  name: string
  landingUrl: string
  startDate: string
  endDate?: string | null
}

export type UpdateCommissionRequest = Versioned & {
  commissionType: CommissionType
  commissionValue: number
}

export type CampaignView = Versioned & {
  id: string
  advertiserId: string
  campaignCode: string
  name: string
  landingUrl: string
  status: CampaignStatus
  commissionType: CommissionType
  commissionValue: number
  startDate: string
  endDate?: string | null
  participationMode?: 'Open' | 'ApprovalRequired'
  termsVersion?: number
}

export type CommissionView = {
  campaignId: string
  commissionType: CommissionType
  commissionValue: number
  updatedAt: string
}

export type RotatePostbackCredentialResponse = {
  campaignId: string
  campaignCode: string
  apiKey: string
  secret: string
  rotatedAt: string
}

export const campaignsApi = {
  async search(filter: QueryFilter) {
    const response = await managementHttpClient.post<ApiResponse<PagedResult<CampaignView>>>(
      '/api/v1/campaigns/search',
      filter,
    )
    return unwrapApiResponse(response.data, 'Không thể tải danh sách chiến dịch.')
  },

  async create(request: CreateCampaignRequest) {
    const response = await managementHttpClient.post<ApiResponse<{ id: string }>>('/api/v1/campaigns', request)
    return unwrapApiResponse(response.data, 'Không thể tạo chiến dịch.')
  },

  // Gửi phiên bản đã đọc cùng nội dung form để server phát hiện ghi đè dữ liệu cũ.
  async update(id: string, request: UpdateCampaignRequest) {
    const response = await managementHttpClient.put<ApiResponse<null>>(`/api/v1/campaigns/${id}`, request)
    return ensureApiSuccess(response.data, 'Không thể cập nhật chiến dịch.')
  },

  async activate(id: string, rowVersion: string) {
    const response = await managementHttpClient.post<ApiResponse<null>>(`/api/v1/campaigns/${id}/activate`, { rowVersion })
    return ensureApiSuccess(response.data, 'Không thể kích hoạt chiến dịch.')
  },

  async pause(id: string, rowVersion: string) {
    const response = await managementHttpClient.post<ApiResponse<null>>(`/api/v1/campaigns/${id}/pause`, { rowVersion })
    return ensureApiSuccess(response.data, 'Không thể tạm dừng chiến dịch.')
  },

  async end(id: string, rowVersion: string) {
    const response = await managementHttpClient.post<ApiResponse<null>>(`/api/v1/campaigns/${id}/end`, { rowVersion })
    return ensureApiSuccess(response.data, 'Không thể kết thúc chiến dịch.')
  },

  async updateCommission(id: string, request: UpdateCommissionRequest) {
    const response = await managementHttpClient.put<ApiResponse<CommissionView>>(
      `/api/v1/campaigns/${id}/commission`,
      request,
    )
    return unwrapApiResponse(response.data, 'Không thể cập nhật hoa hồng.')
  },

  async rotatePostbackCredential(id: string, rowVersion: string) {
    const response = await managementHttpClient.post<ApiResponse<RotatePostbackCredentialResponse>>(
      `/api/v1/campaigns/${id}/postback-credential/rotate`,
      { rowVersion },
    )
    return unwrapApiResponse(response.data, 'Không thể tạo lại thông tin kết nối chuyển đổi.')
  },
}
