import type { ApiResponse } from '../shared/types/api'
import type { CurrentUser, LoginCaptcha, LoginRequest, LoginResponse, RefreshTokenRequest } from '../auth/authTypes'
import { unwrapApiResponse } from './apiResponse'
import { managementHttpClient } from './httpClient'

export const authApi = {
  async loginCaptcha() {
    const response = await managementHttpClient.get<ApiResponse<LoginCaptcha>>('/api/v1/auth/captcha')
    return unwrapApiResponse(response.data)
  },

  async oauthProviders() {
    const response = await managementHttpClient.get<ApiResponse<{ id: string; name: string; enabled: boolean }[]>>('/api/v1/auth/oauth/providers')
    return unwrapApiResponse(response.data)
  },

  async prepareOAuth(request: { codeChallenge: string; state: string; currentPassword?: string }, intent: 'login' | 'link') {
    const path = intent === 'link' ? 'link' : 'prepare'
    const response = await managementHttpClient.post<ApiResponse<{ authorizationUrl: string }>>(`/api/v1/auth/oauth/google/${path}`, request)
    return unwrapApiResponse(response.data)
  },

  // Gửi verifier cùng mã callback để server xác nhận đúng trình duyệt đã bắt đầu OAuth.
  async exchangeOAuth(code: string, codeVerifier: string) {
    const response = await managementHttpClient.post<ApiResponse<{ linked: boolean; session: LoginResponse | null }>>('/api/v1/auth/oauth/exchange', { code, codeVerifier })
    return unwrapApiResponse(response.data)
  },

  async externalIdentities() {
    const response = await managementHttpClient.get<ApiResponse<{ provider: string; email: string; linkedAt: string }[]>>('/api/v1/auth/oauth/identities')
    return unwrapApiResponse(response.data)
  },

  async unlinkGoogle(currentPassword: string) {
    const response = await managementHttpClient.delete<ApiResponse<{ revoked: boolean }>>('/api/v1/auth/oauth/google/link', { data: { currentPassword } })
    return unwrapApiResponse(response.data)
  },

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
