import type { ApiResponse } from '../shared/types/api'
import { localizedApiMessage } from '../shared/utils/errors'

// Lệnh ghi có thể thành công với data null nên chỉ kiểm cờ kết quả.
export function ensureApiSuccess(response: ApiResponse<unknown>, fallbackMessage = 'Không thể xử lý yêu cầu.'): void {
  if (!response.success) throw new Error(localizedApiMessage(response.errorCode, response.message, fallbackMessage))
}

// Truy vấn cần dữ liệu thật để màn hình không dùng giá trị null như kết quả hợp lệ.
export function unwrapApiResponse<T>(response: ApiResponse<T>, fallbackMessage = 'Không thể xử lý yêu cầu.'): T {
  if (!response.success || response.data === null) {
    throw new Error(localizedApiMessage(response.errorCode, response.message, fallbackMessage))
  }

  return response.data
}
