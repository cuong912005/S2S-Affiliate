import type { ApiResponse, PagedResult, QueryFilter } from '../shared/types/api'
import { unwrapApiResponse } from './apiResponse'
import { managementHttpClient } from './httpClient'

export type ConversionStatus = 'Pending' | 'Approved' | 'Rejected' | 'Fraud' | 'Paid'

export type ConversionView = {
  id: string
  clickId?: string | null
  campaignId: string
  orderId: string
  orderAmount: number
  commissionAmount: number
  fraudScore: number
  status: ConversionStatus
  convertedAt: string
}

export type ApproveConversionRequest = {
  note?: string | null
}

export type RejectConversionRequest = {
  reason: string
}

export type BulkApproveConversionsRequest = {
  conversionIds: string[]
  note?: string | null
}

export const conversionsApi = {
  async search(filter: QueryFilter) {
    const response = await managementHttpClient.post<ApiResponse<PagedResult<ConversionView>>>(
      '/api/v1/conversions/search',
      filter,
    )
    return unwrapApiResponse(response.data, 'Không thể tải danh sách chuyển đổi.')
  },

  async getById(id: string) {
    const response = await managementHttpClient.get<ApiResponse<ConversionView>>(`/api/v1/conversions/${id}`)
    return unwrapApiResponse(response.data, 'Không thể tải chi tiết chuyển đổi.')
  },

  async approve(id: string, request: ApproveConversionRequest) {
    const response = await managementHttpClient.post<ApiResponse<null>>(`/api/v1/conversions/${id}/approve`, request)
    return unwrapApiResponse(response.data, 'Không thể duyệt chuyển đổi.')
  },

  async reject(id: string, request: RejectConversionRequest) {
    const response = await managementHttpClient.post<ApiResponse<null>>(`/api/v1/conversions/${id}/reject`, request)
    return unwrapApiResponse(response.data, 'Không thể từ chối chuyển đổi.')
  },

  async bulkApprove(request: BulkApproveConversionsRequest) {
    const response = await managementHttpClient.post<ApiResponse<null>>('/api/v1/conversions/bulk-approve', request)
    return unwrapApiResponse(response.data, 'Không thể duyệt nhiều chuyển đổi.')
  },
}
