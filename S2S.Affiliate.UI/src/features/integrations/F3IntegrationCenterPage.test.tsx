// @vitest-environment jsdom
import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { cleanup, fireEvent, render, screen, waitFor } from '@testing-library/react'
import { afterEach, beforeAll, beforeEach, expect, it, vi } from 'vitest'
import { integrationsApi } from '../../api/integrationsApi'
import { IntegrationCenterPage } from './IntegrationCenterPage'

vi.mock('../../api/campaignsApi', () => ({ campaignsApi: { search: vi.fn().mockResolvedValue({ items: [{ id: 'campaign-1', name: 'Campaign', campaignCode: 'C1' }] }) } }))
vi.mock('../../api/integrationsApi', () => ({ integrationsApi: { sessions: vi.fn(), attempts: vi.fn(), create: vi.fn(), click: vi.fn(), postback: vi.fn(), revoke: vi.fn() } }))
vi.mock('../../auth/useAuth', () => ({ useAuth: () => ({ currentUser: { userId: 'user-1' }, hasAnyPermission: () => true }) }))
vi.mock('antd', async (original) => {
  const actual = await original<typeof import('antd')>()
  return { ...actual, App: { useApp: () => ({ message: { success: vi.fn(), error: vi.fn() } }) },
    Select: (props: { 'aria-label': string; value?: string; onChange: (value: string) => void; options?: { value: string; label: string }[]; disabled?: boolean }) =>
      <select aria-label={props['aria-label']} value={props.value ?? ''} onChange={e => props.onChange(e.target.value)} disabled={props.disabled}>
        <option value="">Chọn</option>{props.options?.map(option => <option key={option.value} value={option.value}>{option.label}</option>)}
      </select>,
  }
})

beforeAll(() => {
  const randomUUID = globalThis.crypto.randomUUID.bind(globalThis.crypto)
  vi.stubGlobal('crypto', { randomUUID,
    subtle: { importKey: vi.fn().mockResolvedValue({}), sign: vi.fn().mockResolvedValue(new Uint8Array(32).buffer) },
  })
  vi.stubGlobal('ResizeObserver', class { observe = vi.fn(); unobserve = vi.fn(); disconnect = vi.fn() })
  Object.defineProperty(window, 'matchMedia', { writable: true, value: vi.fn().mockImplementation(() => ({ matches: false,
    addListener: vi.fn(), removeListener: vi.fn(), addEventListener: vi.fn(), removeEventListener: vi.fn() })) })
  const original = window.getComputedStyle
  vi.spyOn(window, 'getComputedStyle').mockImplementation(element => original(element))
})
beforeEach(() => {
  vi.clearAllMocks()
  vi.mocked(integrationsApi.sessions).mockResolvedValue([])
  vi.mocked(integrationsApi.attempts).mockResolvedValue({ items: [], totalItems: 0, pageIndex: 1, pageSize: 20 })
  vi.mocked(integrationsApi.create).mockResolvedValue({ session: { id: 'session-1', campaignId: 'campaign-1', campaignCode: 'C1', createdAt: '2026-11-01T00:00:00Z',
    expiresAt: '2030-11-01T00:00:00Z', revoked: false, protocol: 'legacy-hmac-sha256', commissionType: 'Percent', commissionValue: 10 }, apiKey: 'sbk_test', secret: 'test-secret', replayed: false })
  vi.mocked(integrationsApi.click).mockResolvedValue({ id: 'click-1', sessionId: 'session-1', clickCode: 'sc_test', clickedAt: '2026-11-01T00:00:00Z' })
  vi.mocked(integrationsApi.postback).mockResolvedValue({ accepted: false, orderId: null, code: 'invalid_signature', commissionAmount: null, currency: null,
    steps: [{ name: 'signature', passed: false, code: 'invalid_signature' }], attemptId: 'attempt-1' })
  vi.mocked(integrationsApi.revoke).mockResolvedValue(null)
})
afterEach(cleanup)

async function readyButton(name: string) {
  const button = await screen.findByRole('button', { name: new RegExp(name) })
  await waitFor(() => expect(button.className).not.toContain('ant-btn-loading'))
  return button
}

// Kiểm retry phiên thử và việc giữ dữ liệu mẫu để chẩn đoán tích hợp không tạo dữ liệu thử trùng.
it('runs the sandbox checklist, sends the selected negative preset, and clears credentials on revoke', async () => {
  const storage = vi.spyOn(Storage.prototype, 'setItem')
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } })
  render(<QueryClientProvider client={client}><IntegrationCenterPage /></QueryClientProvider>)
  await screen.findByRole('option', { name: 'Campaign · C1' })
  fireEvent.change(screen.getByRole('combobox', { name: 'Chiến dịch tích hợp' }), { target: { value: 'campaign-1' } })
  fireEvent.click(screen.getByRole('button', { name: 'Tạo phiên 60 phút' }))
  await waitFor(() => expect((screen.getByLabelText('API key sandbox') as HTMLInputElement).value).toBe('sbk_test'))
  fireEvent.click(await readyButton('Tạo click sandbox'))
  await screen.findByText('sc_test')
  fireEvent.click(screen.getByRole('button', { name: 'Mẫu sai HMAC' }))
  await waitFor(() => expect((screen.getByLabelText('Payload sandbox') as HTMLTextAreaElement).value).toContain('0'.repeat(64)))
  fireEvent.click(await readyButton('Gửi postback sandbox'))
  await waitFor(() => expect(integrationsApi.postback).toHaveBeenCalledWith('session-1', 'sbk_test', expect.objectContaining({ clickId: 'sc_test', signature: '0'.repeat(64) })))
  await screen.findByText('Không đạt')
  fireEvent.click(await readyButton('Thu hồi phiên'))
  await waitFor(() => expect((screen.getByLabelText('Secret sandbox') as HTMLInputElement).value).toBe(''))
  expect(integrationsApi.revoke).toHaveBeenCalledWith('session-1')
  expect((await readyButton('Gửi postback sandbox') as HTMLButtonElement).disabled).toBe(true)
  expect(storage).not.toHaveBeenCalled()
  storage.mockRestore()
}, 15_000)
