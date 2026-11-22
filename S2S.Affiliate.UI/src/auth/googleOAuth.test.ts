// @vitest-environment jsdom
import { beforeEach, describe, expect, it, vi } from 'vitest'

const exchange = vi.hoisted(() => vi.fn())
vi.mock('../api/authApi', () => ({ authApi: { exchangeOAuth: exchange } }))

const code = 'c'.repeat(43), state = 's'.repeat(43), verifier = 'v'.repeat(43)

function pending(overrides = {}) {
  sessionStorage.setItem('s2s.oauth.pending', JSON.stringify({
    state, verifier, intent: 'login', returnTo: '/reports', createdAt: Date.now(), ...overrides,
  }))
  window.history.replaceState(null, '', `/oauth/callback#code=${code}&state=${state}`)
}

beforeEach(() => {
  vi.resetModules()
  exchange.mockReset()
  sessionStorage.clear()
  window.history.replaceState(null, '', '/oauth/callback')
})

// Kiểm state, thời hạn và đổi mã một lần để callback không tạo phiên từ luồng giả hoặc đã hết hạn.
describe('Google OAuth callback', () => {
  it('redeems a valid callback only once and clears browser secrets from the URL and storage', async () => {
    pending()
    exchange.mockResolvedValue({ linked: false, session: { accessToken: 'fixture' } })
    const { completeGoogleOAuth } = await import('./googleOAuth')
    const first = completeGoogleOAuth(), second = completeGoogleOAuth()
    expect(first).toBe(second)
    expect(await first).toMatchObject({ returnTo: '/reports', linked: false })
    expect(exchange).toHaveBeenCalledExactlyOnceWith(code, verifier)
    expect(window.location.hash).toBe('')
    expect(sessionStorage.getItem('s2s.oauth.pending')).toBeNull()
  })

  it.each([
    ['state mismatch', { state: 'another-state' }],
    ['expired flow', { createdAt: Date.now() - 11 * 60_000 }],
  ])('rejects %s before exchanging a code', async (_, overrides) => {
    pending(overrides)
    const { completeGoogleOAuth } = await import('./googleOAuth')
    await expect(completeGoogleOAuth()).rejects.toThrow('Phiên OAuth không hợp lệ')
    expect(exchange).not.toHaveBeenCalled()
  })

  it('rejects callbacks without an initiated flow', async () => {
    window.history.replaceState(null, '', `/oauth/callback#code=${code}&state=${state}`)
    const { completeGoogleOAuth } = await import('./googleOAuth')
    await expect(completeGoogleOAuth()).rejects.toThrow('Phiên OAuth không hợp lệ')
    expect(exchange).not.toHaveBeenCalled()
  })

  it('shows a useful cancellation error and consumes the pending flow', async () => {
    pending()
    window.history.replaceState(null, '', '/oauth/callback#error=oauth_failed')
    const { completeGoogleOAuth } = await import('./googleOAuth')
    await expect(completeGoogleOAuth()).rejects.toThrow('bị hủy')
    expect(exchange).not.toHaveBeenCalled()
    expect(sessionStorage.getItem('s2s.oauth.pending')).toBeNull()
  })

  it('does not accept a login response for a linking flow', async () => {
    pending({ intent: 'link' })
    exchange.mockResolvedValue({ linked: false, session: { accessToken: 'fixture' } })
    const { completeGoogleOAuth } = await import('./googleOAuth')
    await expect(completeGoogleOAuth()).rejects.toThrow('Kết quả OAuth không hợp lệ')
  })

  it('returns a linked identity without replacing the current session', async () => {
    pending({ intent: 'link', returnTo: '/profile' })
    exchange.mockResolvedValue({ linked: true, session: null })
    const { completeGoogleOAuth } = await import('./googleOAuth')
    expect(await completeGoogleOAuth()).toEqual({ linked: true, session: null, returnTo: '/profile' })
  })

  it.each(['https://attacker.invalid', '//attacker.invalid', '/\\attacker.invalid', '/\n/attacker.invalid'])('rejects unsafe return path %s', async path => {
    const { safeReturnPath } = await import('./googleOAuth')
    expect(safeReturnPath(path)).toBe('/')
  })
})
