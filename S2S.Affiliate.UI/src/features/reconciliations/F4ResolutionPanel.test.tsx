// @vitest-environment jsdom
import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { cleanup, fireEvent, render, screen, waitFor } from '@testing-library/react'
import { afterEach, beforeAll, expect, it, vi } from 'vitest'
import { ReconciliationResolutionPanel } from './ReconciliationResolutionPanel'
import { reconciliationResolutionsApi as api } from '../../api/reconciliationResolutionsApi'
import type { ReconciliationItemDetailView } from '../../api/reconciliationsApi'
vi.mock('../../api/reconciliationResolutionsApi', () => ({ reconciliationResolutionsApi: { search: vi.fn(), apply: vi.fn() } }))
vi.mock('../../auth/useAuth', () => ({ useAuth: () => ({ hasAnyPermission: () => true }) }))
vi.mock('antd', async original => { const actual = await original<typeof import('antd')>(); return { ...actual, App: { useApp: () => ({ message: { success: vi.fn(), error: vi.fn(), warning: vi.fn() } }) } } })
beforeAll(() => {
  vi.stubGlobal('ResizeObserver', class { observe = vi.fn(); unobserve = vi.fn(); disconnect = vi.fn() })
  Object.defineProperty(window, 'matchMedia', { writable: true, value: vi.fn(() => ({ matches: false, addListener: vi.fn(), removeListener: vi.fn(), addEventListener: vi.fn(), removeEventListener: vi.fn() })) })
  const original = window.getComputedStyle; vi.spyOn(window, 'getComputedStyle').mockImplementation(e => original(e))
})
afterEach(cleanup)
// Bước xem trước phải chốt quyết định và giữ nguyên khóa, phiên bản khi gửi lại sau lỗi mạng.
it('requires preview and preserves the staged decision identity after a network failure', async () => {
  vi.mocked(api.search).mockResolvedValue({ items: [], pageIndex: 1, pageSize: 10, totalItems: 0, totalPages: 0 })
  vi.mocked(api.apply).mockRejectedValue(new Error('connection lost'))
  const row: ReconciliationItemDetailView = { id: 'item', orderId: 'ORDER-1', outcome: 'Matched', reasonCodes: '[]', conversionId: 'conversion', systemRowVersion: 'snapshot-v1', systemAmount: 100, uploadedAmount: 100, systemCurrency: 'VND', uploadedCurrency: 'VND', systemStatus: 'Pending' }
  render(<QueryClientProvider client={new QueryClient({ defaultOptions: { queries: { retry: false } } })}><ReconciliationResolutionPanel sessionId="session" items={[row]} onReload={vi.fn()} /></QueryClientProvider>)
  await screen.findByText('ORDER-1')
  expect(api.apply).not.toHaveBeenCalled()
  fireEvent.click(screen.getAllByRole('checkbox')[1])
  fireEvent.click(screen.getByRole('button', { name: 'Xem trước 1 dòng' }))
  expect(await screen.findByText('Xác nhận quyết định đối soát')).toBeTruthy()
  fireEvent.click(screen.getByRole('button', { name: 'Áp dụng quyết định' }))
  const retry = await screen.findByRole('button', { name: 'Thử lại cùng quyết định' })
  fireEvent.click(retry)
  await waitFor(() => expect(api.apply).toHaveBeenCalledTimes(2))
  expect(vi.mocked(api.apply).mock.calls[0]).toEqual(vi.mocked(api.apply).mock.calls[1])
  expect(vi.mocked(api.apply).mock.calls[0][1][0]).toMatchObject({ itemId: 'item', expectedConversionVersion: 'snapshot-v1', action: 'ApproveMatched' })
}, 15000)
