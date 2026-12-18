import { authApi } from '../api/authApi'
import type { LoginResponse } from './authTypes'

const storageKey = 's2s.oauth.pending'
type PendingFlow = { verifier: string; state: string; intent: 'login' | 'link'; returnTo: string; createdAt: number }
export type OAuthResult = { linked: boolean; session: LoginResponse | null; returnTo: string }

export function base64Url(bytes: Uint8Array) {
  return btoa(String.fromCharCode(...bytes)).replace(/\+/g, '-').replace(/\//g, '_').replace(/=+$/, '')
}

// Chỉ giữ đường dẫn nội bộ để callback không trở thành điểm chuyển hướng ra trang ngoài.
export function safeReturnPath(value: string) {
  return value.startsWith('/') && !value.startsWith('//') && !value.includes('\\') && !/[\r\n]/.test(value)
    ? value : '/'
}

let completion: Promise<OAuthResult> | null = null

export async function beginGoogleOAuth(intent: 'login' | 'link', returnTo: string, currentPassword?: string) {
  const verifier = base64Url(crypto.getRandomValues(new Uint8Array(32)))
  const state = base64Url(crypto.getRandomValues(new Uint8Array(32)))
  const codeChallenge = base64Url(new Uint8Array(await crypto.subtle.digest('SHA-256', new TextEncoder().encode(verifier))))
  const result = await authApi.prepareOAuth({ codeChallenge, state, currentPassword }, intent)
  const pending: PendingFlow = { verifier, state, intent, returnTo: safeReturnPath(returnTo), createdAt: Date.now() }
  sessionStorage.setItem(storageKey, JSON.stringify(pending))
  completion = null
  window.location.assign(result.authorizationUrl)
}

const oauthErrors: Record<string, string> = {
  oauth_failed: 'Đăng nhập Google bị hủy hoặc không thành công. Vui lòng thử lại.',
  oauth_email_unverified: 'Vui lòng xác minh email Google trước khi liên kết.',
  oauth_invalid_request: 'Phiên đăng nhập đã hết hạn. Vui lòng thử lại.',
}

// Xóa mã khỏi URL và đối chiếu state cục bộ trước khi đổi vé đăng nhập.
async function exchangeCallback(): Promise<OAuthResult> {
  const params = new URLSearchParams(window.location.hash.slice(1))
  window.history.replaceState(null, '', window.location.pathname)
  const stored = sessionStorage.getItem(storageKey)
  sessionStorage.removeItem(storageKey)
  if (params.has('error')) throw new Error(oauthErrors[params.get('error') ?? ''] ?? oauthErrors.oauth_failed)
  let pending: PendingFlow | null = null
  try { pending = stored ? JSON.parse(stored) as PendingFlow : null } catch { /* Thiếu luồng xác thực hoặc luồng không hợp lệ */ }
  const code = params.get('code')
  if (!pending || !code || params.get('state') !== pending.state || Date.now() - pending.createdAt > 10 * 60_000)
    throw new Error('Phiên OAuth không hợp lệ hoặc đã hết hạn. Vui lòng bắt đầu lại từ trang đăng nhập.')
  const result = await authApi.exchangeOAuth(code, pending.verifier)
  if (result.linked !== (pending.intent === 'link') || !result.linked && !result.session)
    throw new Error('Kết quả OAuth không hợp lệ. Vui lòng thử lại.')
  return { ...result, returnTo: safeReturnPath(pending.returnTo) }
}

// React StrictMode có thể gắn component callback hai lần. Dùng chung kết quả để chỉ đổi mã một lần.
export function completeGoogleOAuth() {
  completion ??= exchangeCallback()
  return completion
}
