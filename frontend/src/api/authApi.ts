import type { ApiResponse } from '../shared/types/api'
import type { CurrentUser, LoginRequest, LoginResponse, RefreshTokenRequest } from '../auth/authTypes'
import { unwrapApiResponse } from './apiResponse'
import { managementHttpClient } from './httpClient'

export const authApi = {
  async login(request: LoginRequest) {
    const response = await managementHttpClient.post<ApiResponse<LoginResponse>>('/api/v1/auth/login', request)
    return unwrapApiResponse(response.data)
  },

  async refresh(request: RefreshTokenRequest) {
    const response = await managementHttpClient.post<ApiResponse<LoginResponse>>('/api/v1/auth/refresh', request)
    return unwrapApiResponse(response.data)
  },

  async me() {
    const response = await managementHttpClient.get<ApiResponse<CurrentUser>>('/api/v1/auth/me')
    return unwrapApiResponse(response.data)
  },
}
