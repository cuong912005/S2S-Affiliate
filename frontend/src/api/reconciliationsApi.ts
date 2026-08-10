import type { ApiResponse, PagedResult, QueryFilter } from '../shared/types/api'
import { unwrapApiResponse } from './apiResponse'
import { managementHttpClient } from './httpClient'

export type AsyncTaskStatus = 'Pending' | 'Running' | 'Completed' | 'Failed' | 'Cancelled'

export type CreateReconciliationRequest = {
  campaignId: string
  fromDate: string
  toDate: string
  fileName: string
  objectStorageKey: string
}

export type ReconciliationView = {
  id: string
  campaignId: string
  fromDate: string
  toDate: string
  status: AsyncTaskStatus
  totalRows: number
  matchedRows: number
  mismatchedRows: number
  createdAt: string
}

export type ReconciliationItemView = {
  id: string
  orderId: string
  matchStatus: string
  reason?: string | null
  systemAmount?: number | null
  uploadedAmount?: number | null
}

export const reconciliationsApi = {
  async search(filter: QueryFilter) {
    const response = await managementHttpClient.post<ApiResponse<PagedResult<ReconciliationView>>>(
      '/api/v1/reconciliations/search',
      filter,
    )
    return unwrapApiResponse(response.data, 'Không thể tải danh sách đối soát.')
  },

  async create(request: CreateReconciliationRequest) {
    const response = await managementHttpClient.post<ApiResponse<{ id: string }>>('/api/v1/reconciliations', request)
    return unwrapApiResponse(response.data, 'Không thể tạo yêu cầu đối soát.')
  },

  async getItems(id: string) {
    const response = await managementHttpClient.get<ApiResponse<ReconciliationItemView[]>>(
      `/api/v1/reconciliations/${id}/items`,
    )
    return unwrapApiResponse(response.data, 'Không thể tải dòng đối soát.')
  },

  async apply(id: string) {
    const response = await managementHttpClient.post<ApiResponse<null>>(`/api/v1/reconciliations/${id}/apply`)
    return unwrapApiResponse(response.data, 'Không thể áp dụng kết quả đối soát.')
  },
}
