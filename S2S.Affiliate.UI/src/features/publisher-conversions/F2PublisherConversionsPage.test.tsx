// @vitest-environment jsdom
import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { cleanup, fireEvent, render, screen, waitFor } from '@testing-library/react'
import { MemoryRouter } from 'react-router-dom'
import { afterEach, beforeAll, beforeEach, expect, it, vi } from 'vitest'
import { publisherConversionsApi, type PublisherConversionView } from '../../api/publisherConversionsApi'
import { PublisherConversionsPage } from './PublisherConversionsPage'

vi.mock('../../api/publisherConversionsApi', () => ({ publisherConversionsApi: { search: vi.fn(), getById: vi.fn(), timeline: vi.fn() } }))
vi.mock('../../auth/useAuth', () => ({ useAuth: () => ({ currentUser: { userId: 'publisher' } }) }))
beforeAll(() => {
  vi.stubGlobal('ResizeObserver', class { observe = vi.fn(); unobserve = vi.fn(); disconnect = vi.fn() })
  Object.defineProperty(window, 'matchMedia', { writable: true, value: vi.fn().mockImplementation(() => ({
    matches: false, addListener: vi.fn(), removeListener: vi.fn(), addEventListener: vi.fn(), removeEventListener: vi.fn(),
  })) })
  const getComputedStyle = window.getComputedStyle
  vi.spyOn(window, 'getComputedStyle').mockImplementation((element) => getComputedStyle(element))
})
const conversion: PublisherConversionView = { id: 'conversion-id', campaignId: 'campaign-id', campaignName: 'Chiến dịch mẫu',
  orderId: 'ORDER-F2', convertedAt: '2026-11-01T01:00:00Z', orderAmount: 1000, commissionAmount: 100, refundedAmount: 0,
  currency: 'VND', status: 'Approved', earningsStage: 'Invoiced', publicReasonCode: 'approved', invoiceId: 'invoice-id', invoiceStatus: 'Issued', historyIsPartial: true }
beforeEach(() => {
  vi.clearAllMocks()
  vi.mocked(publisherConversionsApi.search).mockResolvedValue({ items: [conversion], pageIndex: 1, pageSize: 10, totalItems: 1, totalPages: 1 })
  vi.mocked(publisherConversionsApi.getById).mockResolvedValue(conversion)
  vi.mocked(publisherConversionsApi.timeline).mockResolvedValue({ conversionId: conversion.id, isPartial: true, isTruncated: false,
    items: [{ id: 1, occurredAt: conversion.convertedAt, status: 'Approved', orderAmount: 1000, commissionAmount: 100, currency: 'VND',
      publicReasonCode: 'legacy-snapshot', isLegacySnapshot: true }] })
})
afterEach(cleanup)
function show() { const client = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  render(<QueryClientProvider client={client}><MemoryRouter><PublisherConversionsPage /></MemoryRouter></QueryClientProvider>) }

// Trang Publisher chỉ đọc lịch sử công khai và không cung cấp các lệnh duyệt hoặc hoàn tiền.
it('loads owned conversion detail, clearly marks partial history and links its invoice', async () => {
  show()
  expect(await screen.findByText('ORDER-F2')).toBeTruthy()
  expect(screen.getByText('Đã vào hóa đơn')).toBeTruthy()
  fireEvent.click(screen.getByRole('button', { name: /Xem lịch sử/ }))
  expect(await screen.findByText('Lịch sử trước đây chưa đầy đủ')).toBeTruthy()
  expect(await screen.findByText('Trạng thái được ghi nhận khi bắt đầu lưu lịch sử')).toBeTruthy()
  expect(screen.getByRole('link', { name: 'invoice-id' }).getAttribute('href')).toBe('/invoices?invoiceId=invoice-id')
  expect(publisherConversionsApi.getById).toHaveBeenCalledWith('conversion-id')
  expect(publisherConversionsApi.timeline).toHaveBeenCalledWith('conversion-id')
  expect(screen.queryByRole('button', { name: /Duyệt đơn|Từ chối|Hoàn tiền/ })).toBeNull()
})

it('sends the public order filter to the dedicated publisher endpoint', async () => {
  show()
  await screen.findByText('ORDER-F2')
  fireEvent.change(screen.getByRole('searchbox', { name: 'Tìm mã đơn hàng' }), { target: { value: 'ORDER-NEW' } })
  await waitFor(() => expect(publisherConversionsApi.search).toHaveBeenLastCalledWith(expect.objectContaining({ search: 'ORDER-NEW', pageIndex: 1 })))
})
