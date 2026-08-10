import type { LoginResponse } from './authTypes'

const accessTokenKey = 's2s.accessToken'
const refreshTokenKey = 's2s.refreshToken'
const expiresAtKey = 's2s.expiresAt'

export const tokenStorage = {
  getAccessToken() {
    return window.localStorage.getItem(accessTokenKey)
  },

  getRefreshToken() {
    return window.localStorage.getItem(refreshTokenKey)
  },

  saveTokens(tokens: Pick<LoginResponse, 'accessToken' | 'refreshToken' | 'expiresAt'>) {
    window.localStorage.setItem(accessTokenKey, tokens.accessToken)
    window.localStorage.setItem(refreshTokenKey, tokens.refreshToken)
    window.localStorage.setItem(expiresAtKey, tokens.expiresAt)
  },

  clear() {
    window.localStorage.removeItem(accessTokenKey)
    window.localStorage.removeItem(refreshTokenKey)
    window.localStorage.removeItem(expiresAtKey)
  },
}
