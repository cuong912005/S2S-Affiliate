import type { ProductCategoryPerformanceView, ProductPerformanceView, ReportBreakdownView, ReportMetricView } from '../../api/reportsApi'
import type { MetricCardProps } from '../../shared/components/MetricCard'
import { currencyPrecision } from '../../shared/utils/format'

export type ReportKind = 'metric' | 'breakdown' | 'products' | 'categories'
export type ReportData = ReportMetricView | ReportBreakdownView[] | ProductPerformanceView[] | ProductCategoryPerformanceView[]
export type ReportRow = ReportBreakdownView | ProductPerformanceView | ProductCategoryPerformanceView

export function reportCurrencies(data: ReportData | undefined): string[] {
  if (!Array.isArray(data)) return []
  return [...new Set(data.flatMap((row) => 'currency' in row ? [row.currency] : []))].sort()
}

export function currencyRows<T extends { currency: string }>(rows: T[], currency?: string): T[] {
  return rows.filter((row) => row.currency === currency)
}

// Tính tỷ trọng trong từng tiền tệ vì doanh thu khác đơn vị không có tổng chung hợp lệ.
export function categoryShares(rows: ProductCategoryPerformanceView[]): ProductCategoryPerformanceView[] {
  const totals = new Map<string, number>()
  rows.forEach((row) => totals.set(row.currency, (totals.get(row.currency) ?? 0) + row.netRevenue))
  return rows.map((row) => ({ ...row, revenueShare: (totals.get(row.currency) ?? 0) > 0 ? row.netRevenue / totals.get(row.currency)! * 100 : 0 }))
}

// Gian lận là phần của tổng chuyển đổi nên phải trừ trước khi vẽ phần còn lại.
export function conversionDistribution(metric: Pick<ReportMetricView, 'conversions' | 'suspiciousCount'>) {
  const suspicious = Math.min(Math.max(metric.suspiciousCount, 0), Math.max(metric.conversions, 0))
  return [{ name: 'Chuyển đổi khác', value: Math.max(metric.conversions - suspicious, 0) }, { name: 'Đánh dấu gian lận', value: suspicious }]
}

// Không cộng số đơn theo dòng sản phẩm vì một đơn có thể xuất hiện ở nhiều dòng hàng.
export function reportCards(kind: ReportKind, data: ReportData, currency?: string): MetricCardProps[] {
  if (kind === 'metric' && !Array.isArray(data)) {
    return [
      { title: 'Lượt nhấp', value: data.clicks, hint: 'Tổng lượt nhấp trong kỳ', tone: 'blue' },
      { title: 'Chuyển đổi', value: data.conversions, hint: 'Tất cả trạng thái chuyển đổi' },
      { title: 'Tỷ lệ chuyển đổi', value: data.conversionRate, precision: 2, suffix: '%', hint: 'Chuyển đổi / lượt nhấp', tone: 'violet' },
      { title: 'Doanh thu', value: data.revenue, hint: 'Đã duyệt, hoàn một phần hoặc đã thanh toán' },
      { title: 'Hoa hồng', value: data.commission, hint: 'Hoa hồng được ghi nhận trong kỳ', tone: 'blue' },
      { title: 'Đánh dấu gian lận', value: data.suspiciousCount, lowerIsBetter: true, hint: 'Chuyển đổi có trạng thái gian lận', tone: 'amber' },
      { title: 'Sản phẩm đã bán', value: data.unitsSold, hint: 'Tổng số lượng được ghi nhận' },
      { title: 'Doanh thu hàng hóa', value: data.productRevenue, hint: 'Doanh thu từ chi tiết hàng hóa', tone: 'blue' },
      { title: 'Mã hàng phát sinh', value: data.uniqueProducts, hint: 'Số mã hàng khác nhau trong kỳ', tone: 'violet' },
    ]
  }
  if (!Array.isArray(data)) return []
  if (kind === 'breakdown') {
    const rows = data as ReportBreakdownView[]
    const sum = (key: 'clicks' | 'conversions' | 'revenue' | 'commission' | 'unitsSold') => rows.reduce((total, row) => total + row[key], 0)
    const clicks = sum('clicks')
    return [
      { title: 'Lượt nhấp', value: clicks, tone: 'blue' },
      { title: 'Chuyển đổi', value: sum('conversions') },
      { title: 'Tỷ lệ chuyển đổi', value: clicks > 0 ? sum('conversions') / clicks * 100 : 0, precision: 2, suffix: '%', tone: 'violet' },
      { title: 'Doanh thu', value: sum('revenue') },
      { title: 'Hoa hồng', value: sum('commission'), tone: 'blue' },
      { title: 'Sản phẩm đã bán', value: sum('unitsSold'), tone: 'violet' },
    ]
  }
  const rows = currencyRows(data as (ProductPerformanceView | ProductCategoryPerformanceView)[], currency)
  const sum = (key: 'netRevenue' | 'grossRevenue' | 'discountAmount' | 'unitsSold') => rows.reduce((total, row) => total + row[key], 0)
  return [
    { title: 'Doanh thu thuần', value: sum('netRevenue'), precision: currencyPrecision(currency), suffix: currency, hint: 'Sau giảm giá' },
    { title: 'Doanh thu gộp', value: sum('grossRevenue'), precision: currencyPrecision(currency), suffix: currency, hint: 'Trước giảm giá', tone: 'blue' },
    { title: 'Tổng giảm giá', value: sum('discountAmount'), precision: currencyPrecision(currency), suffix: currency, hint: 'Giảm giá trên hàng hóa', tone: 'amber' },
    { title: 'Sản phẩm đã bán', value: sum('unitsSold'), hint: `${rows.length} ${kind === 'products' ? 'dòng hàng hóa' : 'danh mục'}`, tone: 'violet' },
  ]
}
