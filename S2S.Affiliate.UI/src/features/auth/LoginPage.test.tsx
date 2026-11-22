// @vitest-environment jsdom
import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { cleanup, fireEvent, render, screen, waitFor } from '@testing-library/react'
import { MemoryRouter } from 'react-router-dom'
import { afterEach, beforeAll, beforeEach, describe, expect, it, vi } from 'vitest'

import { authApi } from '../../api/authApi'
import { LoginPage } from './LoginPage'

const mocks = vi.hoisted(() => ({ login: vi.fn(), success: vi.fn(), error: vi.fn() }))
vi.mock('../../api/authApi', () => ({ authApi: { loginCaptcha: vi.fn(), oauthProviders: vi.fn() } }))
vi.mock('../../auth/useAuth', () => ({ useAuth: () => ({ isAuthenticated: false, login: mocks.login }) }))
vi.mock('antd', async (original) => ({ ...await original<typeof import('antd')>(), App: { useApp: () => ({ message: mocks }) } }))

const challenge = (id = 'first') => ({ captchaId: id, imageDataUrl: 'data:image/png;base64,fixture', expiresAt: new Date(Date.now() + 120_000).toISOString() })

beforeAll(() => {
  Object.defineProperty(window, 'matchMedia', { writable: true, value: vi.fn().mockImplementation(() => ({
    matches: false, addListener: vi.fn(), removeListener: vi.fn(), addEventListener: vi.fn(), removeEventListener: vi.fn(),
  })) })
  const style = window.getComputedStyle
  vi.spyOn(window, 'getComputedStyle').mockImplementation(element => style(element))
})
beforeEach(() => {
  vi.clearAllMocks()
  vi.mocked(authApi.oauthProviders).mockResolvedValue([])
  vi.mocked(authApi.loginCaptcha).mockResolvedValue(challenge())
  mocks.login.mockResolvedValue(undefined)
})
afterEach(cleanup)

function renderPage() {
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } })
  render(<MemoryRouter><QueryClientProvider client={client}><LoginPage /></QueryClientProvider></MemoryRouter>)
  return client
}

async function fillCredentials() {
  await screen.findByRole('img', { name: 'Ảnh mã xác nhận đăng nhập' })
  fireEvent.change(screen.getByLabelText('Email'), { target: { value: 'fixture@example.invalid' } })
  fireEvent.change(screen.getByLabelText('Mật khẩu'), { target: { value: 'fixture-password' } })
}

describe('login CAPTCHA', () => {
  it('requires the answer and submits it with the server challenge ID', async () => {
    renderPage()
    await fillCredentials()
    fireEvent.click(screen.getByRole('button', { name: 'Đăng nhập' }))
    await screen.findByText('Nhập mã xác nhận')
    expect(mocks.login).not.toHaveBeenCalled()
    fireEvent.change(screen.getByLabelText('Mã xác nhận'), { target: { value: 'ab2c3d' } })
    fireEvent.click(screen.getByRole('button', { name: 'Đăng nhập' }))
    await waitFor(() => expect(mocks.login).toHaveBeenCalledExactlyOnceWith({
      email: 'fixture@example.invalid', password: 'fixture-password', captchaId: 'first', captchaAnswer: 'ab2c3d',
    }))
    expect(mocks.success).toHaveBeenCalled()
  })

  it('gets a new challenge after a rejected login and clears only the CAPTCHA input', async () => {
    mocks.login.mockRejectedValue(new Error('Email hoặc mật khẩu không đúng.'))
    vi.mocked(authApi.loginCaptcha).mockResolvedValueOnce(challenge()).mockResolvedValue(challenge('second'))
    renderPage()
    await fillCredentials()
    fireEvent.change(screen.getByLabelText('Mã xác nhận'), { target: { value: 'AB2C3D' } })
    fireEvent.click(screen.getByRole('button', { name: 'Đăng nhập' }))
    await waitFor(() => expect(authApi.loginCaptcha).toHaveBeenCalledTimes(2))
    await waitFor(() => expect((screen.getByLabelText('Mã xác nhận') as HTMLInputElement).value).toBe(''))
    expect((screen.getByLabelText('Email') as HTMLInputElement).value).toBe('fixture@example.invalid')
    expect((screen.getByLabelText('Mật khẩu') as HTMLInputElement).value).toBe('fixture-password')
    expect(mocks.error).toHaveBeenCalled()
  })

  it('blocks login when loading fails and allows retrying the image', async () => {
    vi.mocked(authApi.loginCaptcha).mockRejectedValueOnce(new Error('Không tải được mã.')).mockResolvedValue(challenge('retry'))
    renderPage()
    await screen.findByText('Chưa tải được mã xác nhận')
    expect((screen.getByRole('button', { name: 'Đăng nhập' }) as HTMLButtonElement).disabled).toBe(true)
    fireEvent.click(screen.getByRole('button', { name: 'Đổi mã xác nhận' }))
    await screen.findByRole('img', { name: 'Ảnh mã xác nhận đăng nhập' })
    await waitFor(() => expect((screen.getByRole('button', { name: 'Đăng nhập' }) as HTMLButtonElement).disabled).toBe(false))
    expect(mocks.login).not.toHaveBeenCalled()
  })

  it('blocks submitting stale image data while a replacement is loading', async () => {
    renderPage()
    await fillCredentials()
    vi.mocked(authApi.loginCaptcha).mockReturnValue(new Promise(() => {}))
    fireEvent.change(screen.getByLabelText('Mã xác nhận'), { target: { value: 'AB2C3D' } })
    fireEvent.click(screen.getByRole('button', { name: 'Đổi mã xác nhận' }))
    await waitFor(() => expect((screen.getByRole('button', { name: 'Đăng nhập' }) as HTMLButtonElement).disabled).toBe(true))
    expect((screen.getByLabelText('Mã xác nhận') as HTMLInputElement).value).toBe('')
    expect(mocks.login).not.toHaveBeenCalled()
  })

  it('automatically refreshes an expired challenge and clears its answer', async () => {
    vi.mocked(authApi.loginCaptcha).mockResolvedValueOnce({ ...challenge(), expiresAt: new Date(Date.now() + 600).toISOString() })
      .mockResolvedValue(challenge('renewed'))
    renderPage()
    await fillCredentials()
    fireEvent.change(screen.getByLabelText('Mã xác nhận'), { target: { value: 'AB2C3D' } })
    await waitFor(() => expect(authApi.loginCaptcha).toHaveBeenCalledTimes(2), { timeout: 3000 })
    expect((screen.getByLabelText('Mã xác nhận') as HTMLInputElement).value).toBe('')
    expect(mocks.login).not.toHaveBeenCalled()
  })
})
