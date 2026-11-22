export type SystemRole = 'Admin' | 'Advertiser' | 'Publisher'

export type LoginRequest = {
  email: string
  password: string
  captchaId: string
  captchaAnswer: string
}

export type LoginCaptcha = {
  captchaId: string
  imageDataUrl: string
  expiresAt: string
}

export type RefreshTokenRequest = {
  refreshToken: string
}

export type LoginResponse = {
  userId: string
  email: string
  role: SystemRole
  accessToken: string
  refreshToken: string
  expiresAt: string
}

export type CurrentUser = {
  userId: string
  email: string
  role: SystemRole
  permissions: string[]
}

// Trạng thái loading giữ UI chờ kiểm tra phiên cũ trước khi quyết định người dùng đã đăng nhập.
export type AuthStatus = 'loading' | 'authenticated' | 'anonymous'
