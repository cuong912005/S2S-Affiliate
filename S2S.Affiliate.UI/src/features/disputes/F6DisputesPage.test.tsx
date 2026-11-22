// @vitest-environment jsdom
import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { cleanup, fireEvent, render, screen, waitFor } from '@testing-library/react'
import { MemoryRouter } from 'react-router-dom'
import { afterEach, beforeAll, beforeEach, expect, it, vi } from 'vitest'
import { disputesApi, type Dispute } from '../../api/disputesApi'
import { DisputesPage } from './DisputesPage'
const auth = vi.hoisted(() => ({ role: 'Publisher', permissions: ['disputes.read-own', 'disputes.respond'] }))
vi.mock('../../auth/useAuth', () => ({ useAuth: () => ({ currentUser: { userId: 'publisher', role: auth.role }, hasAnyPermission: (p: string[]) => p.some(x => auth.permissions.includes(x)) }) }))
vi.mock('../../api/disputesApi', () => ({ disputesApi: { search: vi.fn(), get: vi.fn(), message: vi.fn(), act: vi.fn(), create: vi.fn(), upload: vi.fn(), download: vi.fn() } }))
vi.mock('../../api/conversionsApi', () => ({ conversionsApi: { getById: vi.fn() } }))
vi.mock('antd', async original => { const actual = await original<typeof import('antd')>(); return { ...actual, App: { useApp: () => ({ message: { success: vi.fn(), error: vi.fn() } }) } } })
beforeAll(() => {
  vi.stubGlobal('ResizeObserver', class { observe = vi.fn(); unobserve = vi.fn(); disconnect = vi.fn() })
  Object.defineProperty(window, 'matchMedia', { writable: true, value: vi.fn(() => ({ matches: false, addListener: vi.fn(), removeListener: vi.fn(), addEventListener: vi.fn(), removeEventListener: vi.fn() })) })
  const original = window.getComputedStyle; vi.spyOn(window, 'getComputedStyle').mockImplementation(e => original(e))
})
const item: Dispute = { id: 'case', campaignId: 'campaign', publisherId: 'publisher', advertiserId: 'advertiser', kind: 'Conversion', reason: 'Review', orderReference: 'ORDER-1', status: 'AwaitingAdvertiser', holdActive: true, responseDueAt: '2026-11-04T10:00:00Z', rowVersion: 'version-1' }
beforeEach(() => { vi.clearAllMocks(); auth.role = 'Publisher'; auth.permissions = ['disputes.read-own', 'disputes.respond']; vi.mocked(disputesApi.search).mockResolvedValue([item]); vi.mocked(disputesApi.get).mockResolvedValue({ case: item, messages: [{ id: 'm1', body: 'Public answer', visibility: 'Public', createdAt: '2026-11-01T00:00:00Z' }], attachments: [], transitions: [] }) })
afterEach(cleanup)
function show() { render(<MemoryRouter initialEntries={['/disputes?disputeId=case']}><QueryClientProvider client={new QueryClient({ defaultOptions: { queries: { retry: false }, mutations: { retry: false } } })}><DisputesPage /></QueryClientProvider></MemoryRouter>) }
// Publisher chỉ thấy trao đổi công khai; retry phải giữ nguyên quyết định và phiên bản đã gửi.
it('shows public conversation with no internal-note or resolution controls for Publisher', async () => {
  show(); expect(await screen.findByText('Public answer')).toBeTruthy()
  expect(screen.queryByLabelText('Phạm vi phản hồi')).toBeNull(); expect(screen.queryByRole('button', { name: 'Lưu kết luận' })).toBeNull()
})
it('keeps the same rowVersion and idempotency key when retrying a lost message response', async () => {
  vi.mocked(disputesApi.message).mockRejectedValue(new Error('connection lost'))
  show(); await screen.findByText('Public answer')
  fireEvent.change(screen.getByLabelText('Phản hồi vụ việc'), { target: { value: 'Please review again' } })
  fireEvent.click(screen.getByRole('button', { name: 'Gửi phản hồi' }))
  await waitFor(() => expect(disputesApi.message).toHaveBeenCalledTimes(1))
  await waitFor(() => expect(screen.getByRole('button', { name: 'Gửi phản hồi' }).getAttribute('class')).not.toContain('loading'))
  fireEvent.click(screen.getByRole('button', { name: 'Gửi phản hồi' }))
  await waitFor(() => expect(disputesApi.message).toHaveBeenCalledTimes(2))
  expect(vi.mocked(disputesApi.message).mock.calls[0]).toEqual(vi.mocked(disputesApi.message).mock.calls[1])
  expect(vi.mocked(disputesApi.message).mock.calls[0][1]).toMatchObject({ rowVersion: 'version-1', visibility: 'Public', body: 'Please review again' })
})
