import { useCallback, useEffect, useMemo, useState } from 'react'
import type { PropsWithChildren } from 'react'

import { authApi } from '../api/authApi'
import { AuthContext, type AuthContextValue } from './authContextValue'
import type { AuthStatus, CurrentUser, LoginRequest, LoginResponse } from './authTypes'
import { tokenStorage } from './tokenStorage'

export function AuthProvider({ children }: PropsWithChildren) {
  const [currentUser, setCurrentUser] = useState<CurrentUser | null>(null)
  const [status, setStatus] = useState<AuthStatus>(() => (tokenStorage.getAccessToken() ? 'loading' : 'anonymous'))

  const logout = useCallback(() => {
    tokenStorage.clear()
    setCurrentUser(null)
    setStatus('anonymous')
  }, [])

  const reloadCurrentUser = useCallback(async () => {
    const accessToken = tokenStorage.getAccessToken()

    if (!accessToken) {
      setCurrentUser(null)
      setStatus('anonymous')
      return
    }

    setStatus('loading')

    try {
      const user = await authApi.me()
      setCurrentUser(user)
      setStatus('authenticated')
    } catch {
      logout()
    }
  }, [logout])

  // Chỉ xác nhận đăng nhập sau khi lấy danh tính từ API để không tin quyền dựa trên token lưu cục bộ.
  const acceptOAuthSession = useCallback(async (result: LoginResponse) => {
    tokenStorage.saveTokens(result)
    try {
      const user = await authApi.me()
      setCurrentUser(user)
      setStatus('authenticated')
    } catch (error) {
      logout()
      throw error
    }
  }, [logout])

  const login = useCallback(async (request: LoginRequest) => {
    await acceptOAuthSession(await authApi.login(request))
  }, [acceptOAuthSession])

  useEffect(() => {
    const accessToken = tokenStorage.getAccessToken()

    if (!accessToken) {
      return
    }

    let isActive = true

    authApi
      .me()
      .then((user) => {
        if (!isActive) {
          return
        }

        setCurrentUser(user)
        setStatus('authenticated')
      })
      .catch(() => {
        if (isActive) {
          logout()
        }
      })

    return () => {
      isActive = false
    }
  }, [logout])

  const value = useMemo<AuthContextValue>(() => {
    const permissions = new Set(currentUser?.permissions ?? [])

    return {
      currentUser,
      status,
      isAuthenticated: status === 'authenticated',
      login,
      acceptOAuthSession,
      logout,
      reloadCurrentUser,
      hasPermission: (permission) => permissions.has(permission),
      hasAnyPermission: (requiredPermissions) =>
        requiredPermissions.length === 0 || requiredPermissions.some((permission) => permissions.has(permission)),
    }
  }, [currentUser, login, acceptOAuthSession, logout, reloadCurrentUser, status])

  return <AuthContext.Provider value={value}>{children}</AuthContext.Provider>
}
