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
  OnlyInSystem: 'Chỉ có trong hệ thống',
  OnlyInAdvertiser: 'Chỉ có ở nhà quảng cáo',
  Invalid: 'Không hợp lệ',
  AmountMismatch: 'Lệch số tiền', StatusMismatch: 'Lệch trạng thái', CurrencyMismatch: 'Lệch tiền tệ',
  DateOutOfRange: 'Ngoài kỳ đối soát', DuplicateInFile: 'Trùng trong tệp', InvalidRow: 'Dòng không hợp lệ', MultipleDifferences: 'Lệch nhiều thông tin',
}

export const severityLabels: Record<string, string> = {
  info: 'Thông tin', warning: 'Cảnh báo', critical: 'Nghiêm trọng',
  Info: 'Thông tin', Warning: 'Cảnh báo', Critical: 'Nghiêm trọng',
  Low: 'Thấp', Medium: 'Trung bình', High: 'Cao', Normal: 'Bình thường',
}

export const fraudReviewStatusLabels: Record<string, string> = {
  Open: 'Chờ xử lý', Assigned: 'Đã phân công', Escalated: 'Đã chuyển cấp', Resolved: 'Đã xử lý',
}

export const fraudResolutionLabels: Record<string, string> = {
  Valid: 'Hợp lệ', Fraud: 'Gian lận', Inconclusive: 'Chưa đủ kết luận',
}

export const fraudModelStatusLabels: Record<string, string> = {
  Candidate: 'Chờ thử nghiệm', Shadow: 'Chạy song song', Canary: 'Thử nghiệm giới hạn', Active: 'Đang áp dụng', Retired: 'Đã ngừng', Rejected: 'Đã loại bỏ',
}

export const objectTypeLabels: Record<string, string> = {
  click: 'Lượt nhấp', Click: 'Lượt nhấp', conversion: 'Chuyển đổi', Conversion: 'Chuyển đổi',
}

export const fraudActionLabels: Record<string, string> = {
  Allow: 'Cho phép', Review: 'Yêu cầu kiểm duyệt', BlockRecommended: 'Đề xuất chặn',
  Block: 'Chặn', Flag: 'Đánh dấu', Reject: 'Từ chối', MarkSuspicious: 'Đánh dấu nghi vấn',
}

export const datasetScopeLabels: Record<string, string> = {
  'affiliate-domain': 'Tiếp thị liên kết', 'poc-external': 'Dữ liệu thử nghiệm',
}

export const validationStatusLabels: Record<string, string> = {
  Valid: 'Hợp lệ', Invalid: 'Không hợp lệ', Pending: 'Chờ kiểm tra',
}

const reconciliationReasonLabels: Record<string, string> = {
  amount_mismatch: 'Lệch số tiền', status_mismatch: 'Lệch trạng thái', currency_mismatch: 'Lệch tiền tệ', date_out_of_range: 'Ngoài kỳ đối soát',
  only_in_system: 'Chỉ có trong hệ thống', only_in_advertiser: 'Chỉ có ở nhà quảng cáo', duplicate_in_file: 'Trùng trong tệp',
  order_id_required: 'Thiếu mã đơn hàng', status_required: 'Thiếu trạng thái', status_invalid: 'Trạng thái không hợp lệ',
  order_amount_invalid: 'Số tiền không hợp lệ', currency_required: 'Thiếu tiền tệ', converted_at_invalid: 'Thời gian chuyển đổi không hợp lệ',
  duplicate_order_id: 'Trùng mã đơn hàng', invalid_row: 'Dòng không hợp lệ',
}

// Chấp nhận mảng, JSON và chuỗi mã cũ để kết quả đối soát lịch sử vẫn hiển thị được.
export function reconciliationReasons(value: string[] | string | null | undefined): string {
  if (!value) return '—'
  let codes: string[]
  if (Array.isArray(value)) codes = value
  else {
    try { const parsed: unknown = JSON.parse(value); codes = Array.isArray(parsed) ? parsed.map(String) : [value] }
    catch { codes = value.split(',').map((code) => code.trim()) }
  }
  return codes.map((code) => reconciliationReasonLabels[code] ?? code).join(', ') || '—'
}

export const scoringModeLabels: Record<string, string> = {
  'rule-only': 'Chỉ dùng quy tắc', 'rules-only': 'Chỉ dùng quy tắc', rule_only: 'Chỉ dùng quy tắc',
  active: 'Đang áp dụng', shadow: 'Chạy song song', canary: 'Thử nghiệm giới hạn',
  hybrid: 'Kết hợp quy tắc và mô hình',
  Active: 'Đang áp dụng', Shadow: 'Chạy song song', Canary: 'Thử nghiệm giới hạn', Candidate: 'Chờ thử nghiệm',
}

export function displayLabel(labels: Record<string, string>, value: string | null | undefined) {
  if (!value) {
    return '-'
  }

  return labels[value] ?? value
}
