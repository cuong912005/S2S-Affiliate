import type { ApiResponse } from '../shared/types/api'

export function unwrapApiResponse<T>(response: ApiResponse<T>, fallbackMessage = 'Không thể xử lý yêu cầu.'): T {
  if (!response.success || response.data === null) {
    throw new Error(response.message ?? fallbackMessage)
  }

  return response.data
}
