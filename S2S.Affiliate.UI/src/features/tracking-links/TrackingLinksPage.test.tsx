// @vitest-environment jsdom
import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react'
import { afterEach, beforeAll, beforeEach, expect, it, vi } from 'vitest'

import { trackingLinksApi, type TrackingLinkView } from '../../api/trackingLinksApi'
import { TrackingLinksPage } from './TrackingLinksPage'

vi.mock('../../api/trackingLinksApi', () => ({ trackingLinksApi: { search: vi.fn(), update: vi.fn(), create: vi.fn(), disable: vi.fn() } }))
vi.mock('../../api/campaignsApi', () => ({ campaignsApi: { search: vi.fn().mockResolvedValue({ items: [] }) } }))
vi.mock('../../auth/useAuth', () => ({ useAuth: () => ({ hasAnyPermission: () => true }) }))
vi.mock('antd', async (importOriginal) => {
  const antd = await importOriginal<typeof import('antd')>()
  return { ...antd, App: { useApp: () => ({ message: { success: vi.fn(), error: vi.fn() } }) } }
})

const link: TrackingLinkView = {
  id: 'link-id', campaignId: 'campaign-id', publisherId: 'publisher-id', trackingCode: 'tl_test',
  url: 'https://tracking.example/click/tl_test', source: 'facebook', subId: 'adset-42',
  status: 'Active', createdAt: '2026-01-01T00:00:00Z', rowVersion: 'version-1',
}

beforeAll(() => {
  vi.stubGlobal('ResizeObserver', class { observe = vi.fn(); unobserve = vi.fn(); disconnect = vi.fn() })
  Object.defineProperty(window, 'matchMedia', { writable: true, value: vi.fn().mockImplementation(() => ({
    matches: false, addListener: vi.fn(), removeListener: vi.fn(), addEventListener: vi.fn(), removeEventListener: vi.fn(),
  })) })
  const getComputedStyle = window.getComputedStyle
  vi.spyOn(window, 'getComputedStyle').mockImplementation((element) => getComputedStyle(element))
})

beforeEach(() => {
  vi.clearAllMocks()
  vi.mocked(trackingLinksApi.search).mockResolvedValue({ items: [{ ...link }], pageIndex: 1, pageSize: 10, totalItems: 1, totalPages: 1 })
  vi.mocked(trackingLinksApi.update).mockResolvedValue(undefined)
})
afterEach(cleanup)

// Sửa nguồn phải giữ SubId cũ trừ khi người dùng chủ động xóa giá trị.
it.each([false, true])('editing source preserves SubId unless explicitly cleared (clear=%s)', async (clear) => {
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } })
  render(<QueryClientProvider client={client}><TrackingLinksPage /></QueryClientProvider>)
  fireEvent.click(await screen.findByRole('button', { name: /Sửa/ }))
  const dialog = await screen.findByRole('dialog')
  const subId = within(dialog).getByLabelText('Mã phân nhóm') as HTMLInputElement
  expect(subId.value).toBe('adset-42')
  fireEvent.change(within(dialog).getByLabelText('Nguồn'), { target: { value: 'google' } })
  if (clear) fireEvent.change(subId, { target: { value: '' } })
  fireEvent.click(within(dialog).getByRole('button', { name: 'Lưu thay đổi' }))
  await waitFor(() => expect(trackingLinksApi.update).toHaveBeenCalledWith(link.id, {
    source: 'google', subId: clear ? null : 'adset-42', status: 'Active', rowVersion: 'version-1',
  }))
})
