import { describe, expect, it } from 'vitest'
import type { ProductCategoryPerformanceView, ProductPerformanceView } from '../../api/reportsApi'
import { percentChange, previousRange } from '../../shared/utils/format'
import { categoryShares, conversionDistribution, currencyRows, reportCards, reportCurrencies } from './reportData'

const product = (currency: string, netRevenue: number, conversions = 2): ProductPerformanceView => ({ productId: null, sku: 'A', productName: 'Áo', category: 'Thời trang', currency, conversions, unitsSold: 4, grossRevenue: netRevenue + 10, discountAmount: 10, netRevenue, averageUnitPrice: 25 })
const category = (name: string, currency: string, netRevenue: number): ProductCategoryPerformanceView => ({ category: name, currency, uniqueProducts: 1, conversions: 2, unitsSold: 4, grossRevenue: netRevenue, discountAmount: 0, netRevenue, revenueShare: 0 })

// Tiền tệ và số đơn trùng giữa dòng sản phẩm không được cộng gộp thành chỉ số sai nghĩa.
describe('báo cáo theo loại tiền', () => {
  it('tách tiền tệ khi tổng hợp và không cộng số đơn có thể bị trùng', () => {
    const data = [product('VND', 100), product('VND', 200), product('USD', 20)]
    expect(reportCurrencies(data)).toEqual(['USD', 'VND'])
    expect(currencyRows(data, 'VND')).toHaveLength(2)
    const cards = reportCards('products', data, 'VND')
    expect(cards.find((card) => card.title === 'Doanh thu thuần')?.value).toBe(300)
    expect(cards.find((card) => card.title === 'Sản phẩm đã bán')?.value).toBe(8)
    expect(cards.some((card) => /Đơn hàng/.test(card.title))).toBe(false)
  })
  it('tính tỷ trọng riêng cho mỗi loại tiền, kể cả khi API trả tỷ trọng gộp', () => {
    const shares = categoryShares([category('A', 'VND', 75), category('B', 'VND', 25), category('C', 'USD', 20)])
    expect(shares.map((row) => row.revenueShare)).toEqual([75, 25, 100])
  })
  it('xử lý kỳ so sánh không có loại tiền đang xem', () => {
    expect(reportCards('products', [product('USD', 20)], 'VND')[0].value).toBe(0)
  })
  it('giữ phần thập phân theo loại tiền khi hiển thị', () => {
    expect(reportCards('products', [product('USD', 20.75)], 'USD')[0]).toMatchObject({ value: 20.75, precision: 2 })
    expect(reportCards('products', [product('VND', 100)], 'VND')[0].precision).toBe(0)
  })
  it('không tạo tỷ trọng vô hạn khi doanh thu bằng không', () => {
    expect(categoryShares([category('A', 'VND', 0)])[0].revenueShare).toBe(0)
  })
})

describe('tỷ trọng chuyển đổi và kỳ so sánh', () => {
  it('không cộng trùng chuyển đổi gian lận vào tổng', () => {
    const rows = conversionDistribution({ conversions: 100, suspiciousCount: 20 })
    expect(rows.map((row) => row.value)).toEqual([80, 20])
    expect(rows.reduce((sum, row) => sum + row.value, 0)).toBe(100)
  })
  it('giữ số liệu hợp lệ khi nguồn chưa đồng bộ', () => {
    expect(conversionDistribution({ conversions: 2, suspiciousCount: 3 }).map((row) => row.value)).toEqual([0, 2])
  })
  it('chọn kỳ trước liền kề với cùng số ngày, gồm cả năm nhuận', () => {
    expect(previousRange({ fromDate: '2024-03-01', toDate: '2024-03-30', campaignId: 'A' })).toEqual({ fromDate: '2024-01-31', toDate: '2024-02-29', campaignId: 'A' })
    expect(previousRange({ fromDate: '2026-01-01', toDate: '2026-01-01' })).toEqual({ fromDate: '2025-12-31', toDate: '2025-12-31' })
  })
  it('không hiển thị mức tăng vô hạn từ kỳ có giá trị bằng không', () => {
    expect(percentChange(10, 0)).toBeNull()
    expect(percentChange(0, 0)).toBe(0)
    expect(percentChange(75, 100)).toBe(-25)
  })
})
