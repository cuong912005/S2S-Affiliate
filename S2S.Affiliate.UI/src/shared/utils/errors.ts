import axios from 'axios'

const errorLabels: Record<string, string> = {
  product_sku_exists: 'Mã SKU đã tồn tại trong danh mục của chủ sở hữu.',
  conversion_type_code_exists: 'Mã loại chuyển đổi đã tồn tại trong danh mục của chủ sở hữu.',
  product_not_found: 'Sản phẩm không tồn tại hoặc nằm ngoài phạm vi quản lý của bạn.',
  conversion_type_not_found: 'Loại chuyển đổi không tồn tại hoặc nằm ngoài phạm vi quản lý của bạn.',
  concurrency_conflict: 'Dữ liệu đã được người khác thay đổi. Thay đổi của bạn chưa được lưu. Vui lòng tải lại dữ liệu và kiểm tra trước khi lưu lại.',
  row_version_required: 'Vui lòng tải lại dữ liệu trước khi lưu thay đổi.',
  invalid_credentials: 'Email hoặc mật khẩu không đúng.',
  invalid_login: 'Email hoặc mật khẩu không đúng.',
  captcha_required: 'Vui lòng nhập mã xác nhận.',
  captcha_invalid: 'Mã xác nhận không đúng hoặc đã hết hạn. Vui lòng nhập mã mới.',
  captcha_unavailable: 'Không thể kiểm tra mã xác nhận. Vui lòng thử lại sau.',
  account_locked: 'Tài khoản đang bị khóa tạm thời. Vui lòng thử lại sau 3 phút.',
  account_inactive: 'Tài khoản không còn hoạt động. Vui lòng liên hệ quản trị viên.',
  invalid_refresh_token: 'Phiên đăng nhập không hợp lệ hoặc đã hết hạn. Vui lòng đăng nhập lại.',
  user_locked: 'Tài khoản đã bị khóa. Vui lòng liên hệ quản trị viên.',
  email_exists: 'Địa chỉ email đã được sử dụng.',
  email_already_exists: 'Địa chỉ email đã được sử dụng.',
  invalid_report_range: 'Ngày kết thúc phải bằng hoặc sau ngày bắt đầu.',
  invalid_export_request: 'Vui lòng chọn loại báo cáo và định dạng xuất.',
  forbidden: 'Bạn chưa có quyền thực hiện thao tác này.',
  unauthorized: 'Phiên đăng nhập đã hết hạn. Vui lòng đăng nhập lại.',
}

// Ưu tiên mã lỗi ổn định để thông báo vẫn nhất quán khi nội dung lỗi server thay đổi.
export function localizedApiMessage(code: string | null | undefined, message: string | null | undefined, fallback: string) {
  if (code && errorLabels[code]) return errorLabels[code]
  // Giữ thông báo nghiệp vụ tiếng Việt. Dùng thông báo theo ngữ cảnh nếu lỗi từ máy chủ chưa được dịch.
  if (message && /[À-ỹĐđ]/.test(message)) return message
  return fallback
}

export function errorMessage(error: unknown, fallback: string) {
  if (axios.isAxiosError(error)) {
    if (!error.response) return 'Không thể kết nối đến hệ thống. Vui lòng kiểm tra kết nối và thử lại.'
    const status = error.response.status
    const data = error.response.data as { errorCode?: string; message?: string } | undefined
    if (data?.errorCode && errorLabels[data.errorCode]) return errorLabels[data.errorCode]
    if (status === 401) return 'Phiên đăng nhập không hợp lệ hoặc đã hết hạn. Vui lòng đăng nhập lại.'
    if (status === 403) return 'Bạn chưa có quyền thực hiện thao tác này.'
    if (status === 409) return 'Dữ liệu đã thay đổi hoặc bị trùng. Vui lòng tải lại và thử lại.'
    if (status === 429) return 'Bạn thao tác quá nhanh. Vui lòng chờ một chút rồi thử lại.'
    return localizedApiMessage(data?.errorCode, data?.message, fallback)
  }
  return error instanceof Error ? localizedApiMessage(undefined, error.message, fallback) : fallback
}
