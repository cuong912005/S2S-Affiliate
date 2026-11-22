import type { ConversionStatus } from './conversionsApi'
import type { InvoiceStatus } from './invoicesApi'
import type { ApiResponse, PagedResult, QueryFilter } from '../shared/types/api'
import { unwrapApiResponse } from './apiResponse'
import { managementHttpClient } from './httpClient'

export type PublisherConversionView = {
  id: string; campaignId: string; campaignName: string; orderId: string; convertedAt: string
  orderAmount: number; commissionAmount: number; refundedAmount: number; currency: string
  status: ConversionStatus; earningsStage: string; publicReasonCode: string
  invoiceId?: string | null; invoiceStatus?: InvoiceStatus | null; historyIsPartial: boolean
}
export type PublisherConversionTimeline = {
  conversionId: string; isPartial: boolean; isTruncated: boolean
  items: Array<{ id: number; occurredAt: string; status: ConversionStatus; orderAmount: number
    commissionAmount: number; currency: string; publicReasonCode: string; invoiceId?: string | null; isLegacySnapshot: boolean }>
}
// Dùng endpoint công khai riêng của Publisher để không lấy dữ liệu quản trị của đơn.
export const publisherConversionsApi = {
  async search(filter: QueryFilter) {
    const response = await managementHttpClient.post<ApiResponse<PagedResult<PublisherConversionView>>>('/api/v1/publisher/conversions/search', filter)
    return unwrapApiResponse(response.data, 'Không thể tải đơn hàng.')
  },
  async getById(id: string) {
    const response = await managementHttpClient.get<ApiResponse<PublisherConversionView>>(`/api/v1/publisher/conversions/${id}`)
    return unwrapApiResponse(response.data, 'Không thể tải chi tiết đơn hàng.')
  },
  async timeline(id: string) {
    const response = await managementHttpClient.get<ApiResponse<PublisherConversionTimeline>>(`/api/v1/publisher/conversions/${id}/timeline`)
    return unwrapApiResponse(response.data, 'Không thể tải lịch sử đơn hàng.')
  },
}
