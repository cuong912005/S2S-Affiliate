import type { ConversionStatus } from '../../api/conversionsApi'

export type ReviewAction =
  | 'approve'
  | 'reject'
  | 'fraud'
  | 'cancel'
  | 'refund'
  | 'adjustRevenue'
  | 'adjustSaleAmount'

// Giới hạn thao tác theo vòng đời để người dùng không mở form cho quyết định chắc chắn bị Core từ chối.
export function canRunAction(status: ConversionStatus, action: ReviewAction) {
  if (status === 'Pending') {
    return action !== 'refund'
  }

  if (status === 'Approved' || status === 'PartiallyRefunded') {
    return ['fraud', 'cancel', 'refund', 'adjustRevenue', 'adjustSaleAmount'].includes(action)
  }

  return false
}
