import type { ApiResponse, PagedResult, QueryFilter } from '../shared/types/api'
import { ensureApiSuccess, unwrapApiResponse } from './apiResponse'
import { managementHttpClient } from './httpClient'

export type InvoiceStatus = 'Draft' | 'Issued' | 'Paid' | 'Cancelled'

export type GenerateInvoiceRequest = {
  publisherId: string
  periodFrom: string
  periodTo: string
  currency?: string
}

export type MarkInvoicePaidRequest = {
  paidAt: string
  paymentReference?: string | null
}

export type InvoiceView = {
  id: string
  publisherId: string
  periodFrom: string
  periodTo: string
  totalAmount: number
  currency: string
  status: InvoiceStatus
  issuedAt?: string | null
  paidAt?: string | null
  paymentReference?: string | null
}

export type InvoiceLineView = {
  id: string
  invoiceId: string
  conversionId: string
  orderId: string
  orderAmount: number
  commissionAmount: number
  currency: string
}

export const invoicesApi = {
  async search(filter: QueryFilter) {
    const response = await managementHttpClient.post<ApiResponse<PagedResult<InvoiceView>>>(
      '/api/v1/invoices/search',
      filter,
    )
    return unwrapApiResponse(response.data, 'Không thể tải danh sách hóa đơn.')
  },

  async getLines(id: string) {
    const response = await managementHttpClient.get<ApiResponse<InvoiceLineView[]>>(`/api/v1/invoices/${id}/lines`)
    return unwrapApiResponse(response.data, 'Không thể tải dòng hóa đơn.')
  },

  async generate(request: GenerateInvoiceRequest) {
    const response = await managementHttpClient.post<ApiResponse<{ id: string }>>('/api/v1/invoices/generate', request)
    return unwrapApiResponse(response.data, 'Không thể tạo hóa đơn.')
  },

  async issue(id: string) {
    const response = await managementHttpClient.post<ApiResponse<null>>(`/api/v1/invoices/${id}/issue`)
    return ensureApiSuccess(response.data, 'Không thể phát hành hóa đơn.')
  },

  async markPaid(id: string, request: MarkInvoicePaidRequest) {
    const response = await managementHttpClient.post<ApiResponse<null>>(`/api/v1/invoices/${id}/mark-paid`, request)
    return ensureApiSuccess(response.data, 'Không thể ghi nhận thanh toán.')
  },

  async cancel(id: string) {
    const response = await managementHttpClient.post<ApiResponse<null>>(`/api/v1/invoices/${id}/cancel`)
    return ensureApiSuccess(response.data, 'Không thể hủy hóa đơn.')
  },

  async download(id: string) {
    const response = await managementHttpClient.get<ApiResponse<unknown>>(`/api/v1/invoices/${id}/download`)
    return unwrapApiResponse(response.data, 'Không thể tải dữ liệu hóa đơn.')
  },
}
