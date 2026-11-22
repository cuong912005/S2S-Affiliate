import type { ApiResponse, PagedResult, QueryFilter } from '../shared/types/api'
import { managementHttpClient } from './httpClient'
import { unwrapApiResponse } from './apiResponse'

export type ResolutionAction = 'ApproveMatched' | 'AdjustMismatch' | 'Ignore' | 'RequestInvestigation'
export type ResolutionLine = { itemId: string; action: ResolutionAction; idempotencyKey: string; expectedConversionVersion?: string; reason?: string; saleAmount?: number; commissionAmount?: number }
export type ResolutionSnapshot = { status: string; orderAmount: number; commissionAmount: number; currency: string; rowVersion: string }
export type ResolutionResult = { id: string; reconciliationId: string; itemId: string; conversionId?: string; action: ResolutionAction; status: 'Applied' | 'Conflict' | 'Rejected'; errorCode?: string; errorMessage?: string; before?: ResolutionSnapshot; after?: ResolutionSnapshot; createdAt: string; replayed: boolean; retryable: boolean }

export const reconciliationResolutionsApi = {
  // Giữ danh tính quyết định của từng dòng trong batch để gửi lại không áp dụng hai lần.
  async apply(id: string, lines: ResolutionLine[]) {
    const response = await managementHttpClient.post<ApiResponse<ResolutionResult[]>>(`/api/v1/reconciliations/${id}/resolutions`, { lines })
    return unwrapApiResponse(response.data, 'Không thể áp dụng kết quả đối soát.')
  },
  async search(id: string, filter: QueryFilter) {
    const response = await managementHttpClient.post<ApiResponse<PagedResult<ResolutionResult>>>(`/api/v1/reconciliations/${id}/resolutions/search`, filter)
    return unwrapApiResponse(response.data, 'Không thể tải lịch sử quyết định.')
  },
}
