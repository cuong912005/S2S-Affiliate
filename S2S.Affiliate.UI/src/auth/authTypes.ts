export type SystemRole = 'Admin' | 'Advertiser' | 'Publisher'

export type LoginRequest = {
  email: string
  password: string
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

export type AuthStatus = 'loading' | 'authenticated' | 'anonymous'
