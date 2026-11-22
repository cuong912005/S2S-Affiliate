// @vitest-environment jsdom
import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { act, cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react'
import { AxiosError } from 'axios'
import { afterEach, beforeAll, beforeEach, describe, expect, it, vi } from 'vitest'

import { campaignsApi, type CampaignView } from '../../api/campaignsApi'
import { CampaignsPage } from './CampaignsPage'

const messages = vi.hoisted(() => ({ success: vi.fn(), error: vi.fn() }))

vi.mock('../../api/campaignsApi', () => ({ campaignsApi: { search: vi.fn(), update: vi.fn(), updateCommission: vi.fn() } }))
vi.mock('../../auth/useAuth', () => ({ useAuth: () => ({ hasAnyPermission: () => true }) }))
vi.mock('antd', async (importOriginal) => {
  const antd = await importOriginal<typeof import('antd')>()
  return { ...antd, App: { useApp: () => ({ message: messages }) } }
})

const campaign: CampaignView = {
  id: '00000000-0000-0000-0000-000000000001', advertiserId: 'advertiser',
  campaignCode: 'campaign', name: 'Original campaign', landingUrl: 'https://example.com',
  status: 'Active', commissionType: 'Percent', commissionValue: 10,
  startDate: '2026-01-01', endDate: null, rowVersion: 'snapshot-v1',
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
  vi.mocked(campaignsApi.search).mockResolvedValue({ items: [{ ...campaign }], pageIndex: 1, pageSize: 10, totalItems: 1, totalPages: 1 })
})

afterEach(cleanup)

function renderPage() {
  const client = new QueryClient({ defaultOptions: { queries: { retry: false, staleTime: Infinity } } })
  render(<QueryClientProvider client={client}><CampaignsPage /></QueryClientProvider>)
  return client
}

function conflictError() {
  const error = new AxiosError('Conflict')
  error.response = { status: 409, data: { errorCode: 'concurrency_conflict' } } as NonNullable<AxiosError['response']>
  return error
}

// Form đang mở phải giữ phiên bản cũ dù danh sách nền vừa nhận bản cập nhật từ người khác.
describe('saving an old campaign form', () => {
  it('keeps the original version and user input after a conflict, even when the list refreshes', async () => {
    vi.mocked(campaignsApi.update).mockRejectedValue(conflictError())
    const client = renderPage()
    fireEvent.click(await screen.findByRole('button', { name: /Sửa/ }))
    const dialog = await screen.findByRole('dialog')
    const name = within(dialog).getByLabelText('Tên chiến dịch') as HTMLInputElement
    fireEvent.change(name, { target: { value: 'My unsaved changes' } })

    // Another user saves while this form remains open; refreshing the list must
    // never upgrade the old form's version independently of its contents.
    await act(async () => {
      client.setQueriesData({ queryKey: ['campaigns'] }, { items: [{ ...campaign, name: 'Saved by another user', rowVersion: 'snapshot-v2' }], pageIndex: 1, pageSize: 10, totalItems: 1, totalPages: 1 })
    })
    fireEvent.click(within(dialog).getByRole('button', { name: 'Lưu thay đổi' }))

    await waitFor(() => expect(campaignsApi.update).toHaveBeenCalledWith(campaign.id, expect.objectContaining({ name: 'My unsaved changes', rowVersion: 'snapshot-v1' })))
    await waitFor(() => expect(messages.error).toHaveBeenCalledWith(expect.stringContaining('Thay đổi của bạn chưa được lưu')))
    expect(messages.success).not.toHaveBeenCalled()
    expect(name.value).toBe('My unsaved changes')
    expect(screen.getByRole('dialog')).toBe(dialog)

    fireEvent.click(within(dialog).getByRole('button', { name: 'Lưu thay đổi' }))
    await waitFor(() => expect(campaignsApi.update).toHaveBeenCalledTimes(2))
    expect(vi.mocked(campaignsApi.update).mock.calls[1][1].rowVersion).toBe('snapshot-v1')
  })

  it('sends the commission form version and preserves its value when another edit wins', async () => {
    vi.mocked(campaignsApi.updateCommission).mockRejectedValue(conflictError())
    renderPage()
    fireEvent.click(await screen.findByRole('button', { name: /Hoa hồng/ }))
    const dialog = await screen.findByRole('dialog')
    const amount = within(dialog).getByRole('spinbutton') as HTMLInputElement
    fireEvent.change(amount, { target: { value: '25' } })
    fireEvent.click(within(dialog).getByRole('button', { name: /Lưu/ }))

    await waitFor(() => expect(campaignsApi.updateCommission).toHaveBeenCalledWith(campaign.id, expect.objectContaining({ commissionValue: 25, rowVersion: 'snapshot-v1' })))
    await waitFor(() => expect(messages.error).toHaveBeenCalledWith(expect.stringContaining('Thay đổi của bạn chưa được lưu')))
    expect(amount.value).toBe('25')
    expect(messages.success).not.toHaveBeenCalled()
  })
})
