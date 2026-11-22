import { describe, expect, it } from 'vitest'

import { canRunAction } from './conversionReview'

// Trạng thái kết thúc phải khóa thao tác chỉnh sửa để UI khớp vòng đời đơn tại Core.
describe('conversion review actions', () => {
  it('allows review actions while pending', () => {
    expect(canRunAction('Pending', 'approve')).toBe(true)
    expect(canRunAction('Pending', 'reject')).toBe(true)
    expect(canRunAction('Pending', 'fraud')).toBe(true)
    expect(canRunAction('Pending', 'refund')).toBe(false)
  })

  it('allows cancellation, refund, fraud and adjustments after approval', () => {
    expect(canRunAction('Approved', 'cancel')).toBe(true)
    expect(canRunAction('Approved', 'refund')).toBe(true)
    expect(canRunAction('Approved', 'fraud')).toBe(true)
    expect(canRunAction('Approved', 'adjustRevenue')).toBe(true)
    expect(canRunAction('Approved', 'adjustSaleAmount')).toBe(true)
  })

  it('keeps terminal states immutable', () => {
    for (const status of ['Rejected', 'Fraud', 'Cancelled', 'Refunded', 'Paid'] as const) {
      expect(canRunAction(status, 'approve')).toBe(false)
      expect(canRunAction(status, 'refund')).toBe(false)
    }
  })
})
