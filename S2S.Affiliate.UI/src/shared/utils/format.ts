import dayjs from 'dayjs'
import type { ReportRangeRequest } from '../../api/reportsApi'

export function formatNumber(value: number, precision = 0) {
  return new Intl.NumberFormat('vi-VN', { minimumFractionDigits: precision, maximumFractionDigits: precision }).format(value)
}

export function formatCompact(value: number) {
  return new Intl.NumberFormat('vi-VN', { notation: 'compact', maximumFractionDigits: 1 }).format(value)
}

// Số lẻ phụ thuộc tiền tệ để USD không bị làm tròn như VND.
export function currencyPrecision(currency?: string) {
  if (!currency) return 0
  try {
    return new Intl.NumberFormat('vi-VN', { style: 'currency', currency }).resolvedOptions().maximumFractionDigits ?? 2
  } catch {
    return 2
  }
}

// Kỳ trước bằng 0 không có tỷ lệ tăng hữu hạn nên trả null cho UI diễn đạt phát sinh mới.
export function percentChange(current: number, previous: number): number | null {
  if (previous === 0) return current === 0 ? 0 : null
  return (current - previous) / Math.abs(previous) * 100
}

// Giữ cùng số ngày và liền kỳ để so sánh không lệch độ dài ở biên tháng hoặc năm nhuận.
export function previousRange(range: ReportRangeRequest): ReportRangeRequest {
  const days = dayjs(range.toDate).diff(dayjs(range.fromDate), 'day') + 1
  return { ...range, fromDate: dayjs(range.fromDate).subtract(days, 'day').format('YYYY-MM-DD'), toDate: dayjs(range.fromDate).subtract(1, 'day').format('YYYY-MM-DD') }
}

export function formatPeriod(range: ReportRangeRequest) {
  return `${dayjs(range.fromDate).format('DD/MM/YYYY')} – ${dayjs(range.toDate).format('DD/MM/YYYY')}`
}
