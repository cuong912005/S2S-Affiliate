import type { ApiResponse } from '../shared/types/api'
import { localizedApiMessage } from '../shared/utils/errors'

export function ensureApiSuccess(response: ApiResponse<unknown>, fallbackMessage = 'Không thể xử lý yêu cầu.'): void {
  if (!response.success) throw new Error(localizedApiMessage(response.errorCode, response.message, fallbackMessage))
}

export function unwrapApiResponse<T>(response: ApiResponse<T>, fallbackMessage = 'Không thể xử lý yêu cầu.'): T {
  if (!response.success || response.data === null) {
    throw new Error(localizedApiMessage(response.errorCode, response.message, fallbackMessage))
  }

  return response.data
}
