import type { ApiResponse, PagedResult, QueryFilter } from '../shared/types/api'
import { unwrapApiResponse } from './apiResponse'
import { managementHttpClient } from './httpClient'

export type ConversionStatus =
  | 'Pending'
  | 'Approved'
  | 'Rejected'
  | 'Fraud'
  | 'Paid'
  | 'Cancelled'
  | 'Refunded'
  | 'PartiallyRefunded'

export type ConversionItemView = {
  id: string
  productId?: string | null
  sku: string
  productName: string
  category?: string | null
  quantity: number
  unitPrice: number
  discountAmount: number
  lineAmount: number
  currency: string
}

export type ConversionView = {
  id: string
  clickId?: string | null
  campaignId: string
  publisherId?: string | null
  conversionTypeId?: string | null
  productId?: string | null
  orderId: string
  productSku?: string | null
  productName?: string | null
  quantity: number
  unitPrice?: number | null
  orderAmount: number
  currency: string
  commissionAmount: number
  refundedAmount: number
  fraudScore: number
  status: ConversionStatus
  convertedAt: string
  metadataJson?: string | null
  approvalNote?: string | null
  rejectionReason?: string | null
  reviewedBy?: string | null
  reviewedAt?: string | null
  lastChangeReason?: string | null
  items?: ConversionItemView[] | null
}

export type ApproveConversionRequest = {
  note?: string | null
}

export type RejectConversionRequest = {
  reason: string
}

export type ConversionReasonRequest = {
  reason: string
}

export type RefundConversionRequest = ConversionReasonRequest & {
  refundAmount: number
}

export type AdjustConversionAmountRequest = ConversionReasonRequest & {
  amount: number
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

  async markFraud(id: string, request: ConversionReasonRequest) {
    const response = await managementHttpClient.post<ApiResponse<null>>(`/api/v1/conversions/${id}/mark-fraud`, request)
    return unwrapApiResponse(response.data, 'Không thể đánh dấu conversion gian lận.')
  },

  async cancel(id: string, request: ConversionReasonRequest) {
    const response = await managementHttpClient.post<ApiResponse<null>>(`/api/v1/conversions/${id}/cancel`, request)
    return unwrapApiResponse(response.data, 'Không thể hủy conversion.')
  },

  async refund(id: string, request: RefundConversionRequest) {
    const response = await managementHttpClient.post<ApiResponse<null>>(`/api/v1/conversions/${id}/refund`, request)
    return unwrapApiResponse(response.data, 'Không thể hoàn tiền conversion.')
  },

  async adjustRevenue(id: string, request: AdjustConversionAmountRequest) {
    const response = await managementHttpClient.post<ApiResponse<null>>(`/api/v1/conversions/${id}/adjust-revenue`, request)
    return unwrapApiResponse(response.data, 'Không thể điều chỉnh doanh thu hoa hồng.')
  },

  async adjustSaleAmount(id: string, request: AdjustConversionAmountRequest) {
    const response = await managementHttpClient.post<ApiResponse<null>>(`/api/v1/conversions/${id}/adjust-sale-amount`, request)
    return unwrapApiResponse(response.data, 'Không thể điều chỉnh giá trị đơn hàng.')
  },

  async bulkApprove(request: BulkApproveConversionsRequest) {
    const response = await managementHttpClient.post<ApiResponse<null>>('/api/v1/conversions/bulk-approve', request)
    return unwrapApiResponse(response.data, 'Không thể duyệt nhiều chuyển đổi.')
  },
}
