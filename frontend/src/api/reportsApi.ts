import type { ApiResponse } from '../shared/types/api'
import { unwrapApiResponse } from './apiResponse'
import { dashboardHttpClient } from './httpClient'

export type ReportRangeRequest = {
  fromDate: string
  toDate: string
  campaignId?: string | null
  publisherId?: string | null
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
  format: string
}

export type ExportTaskView = {
  taskId: string
  reportType: string
  status: 'Pending' | 'Running' | 'Completed' | 'Failed' | 'Cancelled'
  resultUrl?: string | null
  errorMessage?: string | null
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
    const response = await dashboardHttpClient.post<ApiResponse<ExportTaskView>>('/api/v1/reports/export', request)
    return unwrapApiResponse(response.data, 'Không thể tạo tác vụ xuất báo cáo.')
  },

  async getExportTask(taskId: string) {
    const response = await dashboardHttpClient.get<ApiResponse<ExportTaskView>>(`/api/v1/reports/export-tasks/${taskId}`)
    return unwrapApiResponse(response.data, 'Không thể tải trạng thái tác vụ xuất báo cáo.')
  },
}
