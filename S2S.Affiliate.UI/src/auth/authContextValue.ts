import { createContext } from 'react'

import type { AuthStatus, CurrentUser, LoginRequest, LoginResponse } from './authTypes'

// Tách trạng thái đang xác minh khỏi ẩn danh để route không chuyển về đăng nhập quá sớm.
export type AuthContextValue = {
  currentUser: CurrentUser | null
  status: AuthStatus
  isAuthenticated: boolean
  login: (request: LoginRequest) => Promise<void>
  acceptOAuthSession: (session: LoginResponse) => Promise<void>
  logout: () => void
  reloadCurrentUser: () => Promise<void>
  hasPermission: (permission: string) => boolean
  hasAnyPermission: (permissions: string[]) => boolean
}

export const AuthContext = createContext<AuthContextValue | null>(null)
