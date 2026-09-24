export const roleLabels: Record<string, string> = {
  Admin: 'Quản trị viên',
  Advertiser: 'Nhà quảng cáo',
  Publisher: 'Nhà phân phối',
}

export const userStatusLabels: Record<string, string> = {
  Active: 'Đang hoạt động',
  Locked: 'Đã khóa',
  Deleted: 'Đã xóa',
}

export const campaignStatusLabels: Record<string, string> = {
  Draft: 'Bản nháp',
  Active: 'Đang chạy',
  Paused: 'Tạm dừng',
  Ended: 'Đã kết thúc',
}

export const trackingLinkStatusLabels: Record<string, string> = {
  Active: 'Đang hoạt động',
  Disabled: 'Đã tắt',
}

export const conversionStatusLabels: Record<string, string> = {
  Pending: 'Chờ duyệt',
  Approved: 'Đã duyệt',
  Rejected: 'Đã từ chối',
  Fraud: 'Gian lận',
  Paid: 'Đã thanh toán',
  Cancelled: 'Đã hủy',
  Refunded: 'Đã hoàn tiền',
  PartiallyRefunded: 'Hoàn tiền một phần',
}

export const taskStatusLabels: Record<string, string> = {
  Pending: 'Đang chờ',
  Running: 'Đang xử lý',
  Completed: 'Hoàn thành',
  Failed: 'Thất bại',
  Cancelled: 'Đã hủy',
}

export const invoiceStatusLabels: Record<string, string> = {
  Draft: 'Bản nháp',
  Issued: 'Đã phát hành',
  Paid: 'Đã thanh toán',
  Cancelled: 'Đã hủy',
}

export const fraudDecisionLabels: Record<string, string> = {
  Valid: 'Hợp lệ',
  Suspicious: 'Nghi vấn',
}

export const fraudRuleStatusLabels: Record<string, string> = {
  Draft: 'Bản nháp',
  Testing: 'Đang thử nghiệm',
  Active: 'Đang áp dụng',
  Disabled: 'Đã tắt',
  Archived: 'Đã lưu trữ',
}

export const matchStatusLabels: Record<string, string> = {
  Matched: 'Khớp',
  Mismatched: 'Lệch',
}

export function displayLabel(labels: Record<string, string>, value: string | null | undefined) {
  if (!value) {
    return '-'
  }

  return labels[value] ?? value
}
