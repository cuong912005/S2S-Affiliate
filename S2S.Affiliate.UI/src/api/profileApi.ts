import type { Versioned, ApiResponse } from '../shared/types/api'
import { ensureApiSuccess, unwrapApiResponse } from './apiResponse'
import { managementHttpClient } from './httpClient'

export type UserProfile = Versioned & {
  id: string
  email: string
  displayName?: string | null
  phoneNumber?: string | null
  companyName?: string | null
  role: string
  lastLoginAt?: string | null
}

export type UpdateUserProfileRequest = Pick<UserProfile, 'displayName' | 'phoneNumber' | 'companyName' | 'rowVersion'>

export type UserSettings = Versioned & {
  locale: 'vi-VN' | 'en-US'
  timezone: string
  emailNotificationsEnabled: boolean
  weeklyReportEnabled: boolean
  productUpdatesEnabled: boolean
}

// Các lệnh ghi hồ sơ chấp nhận data null vì server chỉ xác nhận thao tác thành công.
export const profileApi = {
  async getProfile() {
    const response = await managementHttpClient.get<ApiResponse<UserProfile>>('/api/v1/profile')
    return unwrapApiResponse(response.data, 'Không thể tải hồ sơ.')
  },
  async updateProfile(request: UpdateUserProfileRequest) {
    const response = await managementHttpClient.put<ApiResponse<null>>('/api/v1/profile', request)
    return ensureApiSuccess(response.data, 'Không thể cập nhật hồ sơ.')
  },
  async getSettings() {
    const response = await managementHttpClient.get<ApiResponse<UserSettings>>('/api/v1/profile/settings')
    return unwrapApiResponse(response.data, 'Không thể tải cài đặt.')
  },
  async updateSettings(request: UserSettings) {
    const response = await managementHttpClient.put<ApiResponse<null>>('/api/v1/profile/settings', request)
    return ensureApiSuccess(response.data, 'Không thể cập nhật cài đặt.')
  },
  async changePassword(currentPassword: string, newPassword: string) {
    const response = await managementHttpClient.post<ApiResponse<null>>('/api/v1/profile/change-password', { currentPassword, newPassword })
    return ensureApiSuccess(response.data, 'Không thể đổi mật khẩu.')
  },
}
