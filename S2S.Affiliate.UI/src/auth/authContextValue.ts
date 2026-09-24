import { createContext } from 'react'

import type { AuthStatus, CurrentUser, LoginRequest } from './authTypes'

export type AuthContextValue = {
  currentUser: CurrentUser | null
  status: AuthStatus
  isAuthenticated: boolean
  login: (request: LoginRequest) => Promise<void>
  logout: () => void
  reloadCurrentUser: () => Promise<void>
  hasPermission: (permission: string) => boolean
  hasAnyPermission: (permissions: string[]) => boolean
}

export const AuthContext = createContext<AuthContextValue | null>(null)
