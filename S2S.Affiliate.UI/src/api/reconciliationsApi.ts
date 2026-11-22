import type { ApiResponse, PagedResult, QueryFilter } from '../shared/types/api'
import { unwrapApiResponse } from './apiResponse'
import { managementHttpClient } from './httpClient'
import { downloadExportBlob, type ExportFormat } from '../shared/utils/exportFile'

export type AsyncTaskStatus = 'Pending' | 'Running' | 'Completed' | 'Failed' | 'Cancelled'
export type ReconciliationStage = 'UploadPending' | 'Uploaded' | 'ReadQueued' | 'Reading' | 'Validating' | 'Validated' | 'CompareQueued' | 'Comparing' | 'ExportQueued' | 'Exporting' | 'Completed' | 'Failed' | 'Cancelled'
export type PrepareUploadRequest = { campaignId: string; fromDate: string; toDate: string; profileId?: string; fileName: string; fileSize: number }
export type ReconciliationJobResponse = { reconciliationId: string; taskId: string; status: AsyncTaskStatus; stage: ReconciliationStage; statusUrl: string }
export type ReconciliationStatusView = { reconciliationId: string; status: AsyncTaskStatus; stage: ReconciliationStage; progressPercent: number; totalRows: number; validRows: number; invalidRows: number; matchedRows: number; mismatchedRows: number; resultAvailable: boolean; errorCode?: string; errorMessage?: string }
export type ReconciliationView = { id: string; campaignId: string; fromDate: string; toDate: string; status: AsyncTaskStatus; stage: ReconciliationStage; totalRows: number; matchedRows: number; mismatchedRows: number; createdAt: string }
export type ReconciliationImportRowView = { id: string; rowNumber: number; orderId?: string; status?: string; orderAmount?: number; currency?: string; convertedAt?: string; validationStatus: string; errorCodes: string[] }
export type ReconciliationItemDetailView = { id: string; orderId: string; outcome: string; reasonCodes?: string; conversionId?: string; sourceRowNumber?: number; systemStatus?: string; uploadedStatus?: string; systemAmount?: number; uploadedAmount?: number; systemCurrency?: string; uploadedCurrency?: string; systemConvertedAt?: string; uploadedConvertedAt?: string; amountDifference?: number; systemRowVersion?: string }
export type ReconciliationResultView = { reconciliationId: string; stage: ReconciliationStage; totalRows: number; validRows: number; invalidRows: number; matchedRows: number; mismatchedRows: number; onlyInSystemRows: number; onlyInAdvertiserRows: number; outcomes: Record<string, number>; systemSnapshotAt?: string; completedAt?: string; downloadAvailable: boolean }
export type ReconciliationProfileView = { id: string; name: string; timezone: string; culture: string; amountTolerance: number; version: number }

export const reconciliationsApi = {
  async search(filter: QueryFilter) {
    const response = await managementHttpClient.post<ApiResponse<PagedResult<ReconciliationView>>>('/api/v1/reconciliations/search', filter)
    return unwrapApiResponse(response.data, 'Không thể tải danh sách đối soát.')
  },
  async profiles() { const response = await managementHttpClient.get<ApiResponse<ReconciliationProfileView[]>>('/api/v1/reconciliation-profiles'); return unwrapApiResponse(response.data) },
  async prepareUpload(request: PrepareUploadRequest) {
    const response = await managementHttpClient.post<ApiResponse<{ reconciliationId: string; uploadUrl: string }>>('/api/v1/reconciliations', request)
    return unwrapApiResponse(response.data, 'Không thể chuẩn bị phiên tải lên.')
  },
  // Tải binary trực tiếp để giữ nguyên nội dung XLSX và báo tiến độ theo số byte.
  async uploadFile(id: string, file: File, onProgress?: (percent: number) => void) {
    const response = await managementHttpClient.put<ApiResponse<null>>(`/api/v1/reconciliations/${id}/file`, file, {
      headers: { 'Content-Type': 'application/vnd.openxmlformats-officedocument.spreadsheetml.sheet' },
      onUploadProgress: (event) => onProgress?.(event.total ? Math.round((event.loaded * 100) / event.total) : 0),
    })
    if (!response.data.success) throw new Error(response.data.message ?? 'Không thể tải file lên.')
  },
  async completeUpload(id: string) { const response = await managementHttpClient.post<ApiResponse<null>>(`/api/v1/reconciliations/${id}/upload-complete`, {}); if (!response.data.success) throw new Error(response.data.message ?? 'Không thể xác nhận file.') },
  async read(id: string) { const response = await managementHttpClient.post<ApiResponse<ReconciliationJobResponse>>(`/api/v1/reconciliations/${id}/read`); return unwrapApiResponse(response.data) },
  async status(id: string) { const response = await managementHttpClient.get<ApiResponse<ReconciliationStatusView>>(`/api/v1/reconciliations/${id}/status`); return unwrapApiResponse(response.data) },
  async preview(id: string, filter: QueryFilter) { const response = await managementHttpClient.post<ApiResponse<PagedResult<ReconciliationImportRowView>>>(`/api/v1/reconciliations/${id}/preview/search`, filter); return unwrapApiResponse(response.data) },
  async compare(id: string) { const response = await managementHttpClient.post<ApiResponse<ReconciliationJobResponse>>(`/api/v1/reconciliations/${id}/compare`); return unwrapApiResponse(response.data) },
  async result(id: string) { const response = await managementHttpClient.get<ApiResponse<ReconciliationResultView>>(`/api/v1/reconciliations/${id}/result`); return unwrapApiResponse(response.data) },
  async items(id: string, filter: QueryFilter) { const response = await managementHttpClient.post<ApiResponse<PagedResult<ReconciliationItemDetailView>>>(`/api/v1/reconciliations/${id}/items/search`, filter); return unwrapApiResponse(response.data) },
  async retry(id: string, phase?: 'read' | 'compare' | 'export') { const response = await managementHttpClient.post<ApiResponse<ReconciliationJobResponse>>(`/api/v1/reconciliations/${id}/retry`, { phase }); return unwrapApiResponse(response.data) },
  async cancel(id: string) { await managementHttpClient.post(`/api/v1/reconciliations/${id}/cancel`) },
  // Yêu cầu blob để tệp xuất không bị axios diễn giải thành JSON.
  async downloadResult(id: string, format: ExportFormat = 'xlsx') {
    const response = await managementHttpClient.get<Blob>(`/api/v1/reconciliations/${id}/result/download`, { responseType: 'blob', params: { format } })
    downloadExportBlob(response.data, `reconciliation-${id}`, format)
  },
}
