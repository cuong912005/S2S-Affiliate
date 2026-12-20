import type { ApiResponse } from '../shared/types/api'
import { unwrapApiResponse } from './apiResponse'
import { dashboardHttpClient } from './httpClient'
import { downloadExportBlob, type ExportFormat } from '../shared/utils/exportFile'

export type ReportRangeRequest = {
  fromDate: string
  toDate: string
  campaignId?: string | null
  publisherId?: string | null
  advertiserId?: string | null
  productId?: string | null
  productCategory?: string | null
}

export type RevenueGroup = 'campaign' | 'publisher' | 'advertiser' | 'campaign-publisher' | 'order' | 'product' | 'line'

export type RevenueGridRequest = {
  range: ReportRangeRequest
  groupBy: RevenueGroup
  campaign?: string
  publisher?: string
  advertiser?: string
  order?: string
  product?: string
  currency?: string
  status?: number
  conversionId?: string
  productKey?: string
  withoutPublisher?: boolean
  sortBy: string
  descending: boolean
  pageIndex: number
  pageSize: number
}

export type RevenueAmounts = {
  currency: string
  orders: number
  recognizedOrders: number
  quantity: number
  orderAmount: number
  refundedAmount: number
  revenue: number
  commission: number
}

export type RevenueGridRow = RevenueAmounts & {
  key: string
  campaignId?: string
  campaignCode?: string
  campaignName?: string
  advertiserId?: string
  advertiserName?: string
  publisherId?: string
  publisherName?: string
  conversionId?: string
  orderId?: string
  convertedAt?: string
  conversionStatus?: number
  lineId?: string
  isPlaceholder: boolean
  productKey?: string
  sku?: string
  productName?: string
  category?: string
  itemCurrency?: string
  unitPrice?: number
  discountAmount?: number
  lineAmount?: number
}

export type RevenueGridView = {
  items: RevenueGridRow[]
  totalRows: number
  totals: RevenueAmounts[]
  latestProjectedAt?: string
}

export type ReportMetricView = {
  clicks: number
  conversions: number
  conversionRate: number
  revenue: number
  commission: number
  suspiciousCount: number
  unitsSold: number
  productRevenue: number
  uniqueProducts: number
}

export type ReportBreakdownView = {
  campaignId?: string | null
  publisherId?: string | null
  clicks: number
  conversions: number
  revenue: number
  commission: number
  unitsSold: number
  productRevenue: number
  uniqueProducts: number
}

export type ProductPerformanceView = {
  productId?: string | null
  sku: string
  productName: string
  category?: string | null
  currency: string
  conversions: number
  unitsSold: number
  grossRevenue: number
  discountAmount: number
  netRevenue: number
  averageUnitPrice: number
}

export type ProductCategoryPerformanceView = {
  category: string
  currency: string
  uniqueProducts: number
  conversions: number
  unitsSold: number
  grossRevenue: number
  discountAmount: number
  netRevenue: number
  revenueShare: number
}

export type ExportReportRequest = {
  reportType: string
  range: ReportRangeRequest
  format: ExportFormat
  grid?: RevenueGridRequest
}

export type ExportTaskView = {
  format?: ExportFormat
  taskId: string
  reportType: string
  status: 'Pending' | 'Running' | 'Completed' | 'Failed' | 'Cancelled'
  resultUrl?: string | null
  errorMessage?: string | null
  progressPercent?: number
  attempt?: number
  asOf?: string | null
  expiresAt?: string | null
  sizeBytes?: number | null
  canDownload?: boolean
}

type ExportTaskWire = Omit<ExportTaskView, 'status'> & { status: ExportTaskView['status'] | number }
const exportStates: Record<number, ExportTaskView['status']> = { 1: 'Pending', 2: 'Running', 3: 'Completed', 4: 'Failed', 5: 'Cancelled' }
// Chuẩn hóa enum số và chuỗi về một trạng thái để logic polling không phụ thuộc cách serialize API.
function normalizeTask(task: ExportTaskWire): ExportTaskView {
  const status = typeof task.status === 'number' ? exportStates[task.status] : task.status
  if (!Object.values(exportStates).includes(status)) throw new Error('Trạng thái xuất báo cáo không được hỗ trợ.')
  return { ...task, status }
}

function toQueryParams(range: ReportRangeRequest) {
  return {
    fromDate: range.fromDate,
    toDate: range.toDate,
    campaignId: range.campaignId || undefined,
    publisherId: range.publisherId || undefined,
  }
}

async function getMetric(path: string, range: ReportRangeRequest) {
  const response = await dashboardHttpClient.get<ApiResponse<ReportMetricView>>(path, {
    params: toQueryParams(range),
  })

  return unwrapApiResponse(response.data)
}

export const reportsApi = {
  async getRevenueGrid(request: RevenueGridRequest) {
    const response = await dashboardHttpClient.post<ApiResponse<RevenueGridView>>('/api/v1/reports/revenue-grid', request)
    return unwrapApiResponse(response.data)
  },

  getAdminOverview(range: ReportRangeRequest) {
    return getMetric('/api/v1/reports/admin/overview', range)
  },

  getAdminFraud(range: ReportRangeRequest) {
    return getMetric('/api/v1/reports/admin/fraud', range)
  },

  getAdminRevenue(range: ReportRangeRequest) {
    return getMetric('/api/v1/reports/admin/revenue', range)
  },

  getAdminAuditSummary(range: ReportRangeRequest) {
    return getMetric('/api/v1/reports/admin/audit-summary', range)
  },

  getAdvertiserConversions(range: ReportRangeRequest) {
    return getMetric('/api/v1/reports/advertiser/conversions', range)
  },

  getAdvertiserReconciliation(range: ReportRangeRequest) {
    return getMetric('/api/v1/reports/advertiser/reconciliation', range)
  },

  async getAdvertiserCampaignPerformance(range: ReportRangeRequest) {
    const response = await dashboardHttpClient.get<ApiResponse<ReportBreakdownView[]>>(
      '/api/v1/reports/advertiser/campaign-performance',
      {
        params: toQueryParams(range),
      },
    )

    return unwrapApiResponse(response.data)
  },

  async getAdvertiserProductPerformance(range: ReportRangeRequest) {
    const response = await dashboardHttpClient.get<ApiResponse<ProductPerformanceView[]>>(
      '/api/v1/reports/advertiser/products',
      { params: toQueryParams(range) },
    )

    return unwrapApiResponse(response.data)
  },

  async getAdvertiserProductCategoryPerformance(range: ReportRangeRequest) {
    const response = await dashboardHttpClient.get<ApiResponse<ProductCategoryPerformanceView[]>>(
      '/api/v1/reports/advertiser/product-categories',
      { params: toQueryParams(range) },
    )

    return unwrapApiResponse(response.data)
  },

  getPublisherPerformance(range: ReportRangeRequest) {
    return getMetric('/api/v1/reports/publisher/performance', range)
  },

  getPublisherEarnings(range: ReportRangeRequest) {
    return getMetric('/api/v1/reports/publisher/earnings', range)
  },

  async exportReport(request: ExportReportRequest) {
    const response = await dashboardHttpClient.post<ApiResponse<ExportTaskWire>>('/api/v1/reports/export', request)
    return normalizeTask(unwrapApiResponse(response.data, 'Không thể tạo tác vụ xuất báo cáo.'))
  },

  async getExportTask(taskId: string) {
    const response = await dashboardHttpClient.get<ApiResponse<ExportTaskWire>>(`/api/v1/reports/export-tasks/${taskId}`)
    return normalizeTask(unwrapApiResponse(response.data, 'Không thể tải trạng thái tác vụ xuất báo cáo.'))
  },

  async retryExportTask(taskId: string) {
    const response = await dashboardHttpClient.post<ApiResponse<ExportTaskWire>>(`/api/v1/reports/export-tasks/${taskId}/retry`)
    return normalizeTask(unwrapApiResponse(response.data, 'Không thể thử lại tác vụ.'))
  },

  async downloadExport(taskId: string, format: ExportFormat = 'csv') {
    const response = await dashboardHttpClient.get<Blob>(`/api/v1/reports/export-tasks/${taskId}/download`, { responseType: 'blob' })
    downloadExportBlob(response.data, `report-${taskId}`, format)
  },
}
