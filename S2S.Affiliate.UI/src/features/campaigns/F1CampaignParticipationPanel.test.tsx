// @vitest-environment jsdom
import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { act, cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react'
import { afterEach, beforeAll, beforeEach, describe, expect, it, vi } from 'vitest'
import { campaignParticipationApi as api, type CampaignParticipation } from '../../api/campaignParticipationApi'
import { CampaignParticipationPanel } from './CampaignParticipationPanel'

const state = vi.hoisted(() => ({ role: 'Publisher', success: vi.fn(), error: vi.fn() }))
vi.mock('../../api/campaignParticipationApi', () => ({ campaignParticipationApi: { get: vi.fn(), terms: vi.fn(), applications: vi.fn(), memberships: vi.fn(), command: vi.fn(), configure: vi.fn() } }))
vi.mock('../../auth/useAuth', () => ({ useAuth: () => ({ currentUser: { role: state.role }, hasAnyPermission: () => true }) }))
vi.mock('antd', async original => {
  const antd = await original<typeof import('antd')>()
  return { ...antd, App: { useApp: () => ({ message: { success: state.success, error: state.error } }) } }
})
const campaign = { id: 'campaign-1', advertiserId: 'advertiser', campaignCode: 'code', name: 'Campaign', landingUrl: 'https://example.com', status: 'Active' as const, commissionType: 'Percent' as const, commissionValue: 10, startDate: '2026-01-01', rowVersion: 'c1' }
const detail: CampaignParticipation = { campaignId: campaign.id, participationMode: 'Open', termsVersion: 1, termsContent: 'Terms v1', rowVersion: 'version-one' }

beforeAll(() => {
  vi.stubGlobal('ResizeObserver', class { observe = vi.fn(); unobserve = vi.fn(); disconnect = vi.fn() })
  Object.defineProperty(window, 'matchMedia', { writable: true, value: vi.fn(() => ({ matches: false, addListener: vi.fn(), removeListener: vi.fn(), addEventListener: vi.fn(), removeEventListener: vi.fn() })) })
  const original = window.getComputedStyle
  vi.spyOn(window, 'getComputedStyle').mockImplementation(element => original(element))
})
beforeEach(() => {
  vi.clearAllMocks(); state.role = 'Publisher'
  vi.mocked(api.get).mockResolvedValue({ ...detail })
  vi.mocked(api.applications).mockResolvedValue({ items: [], totalItems: 0, totalPages: 0, pageIndex: 1, pageSize: 10 })
  vi.mocked(api.memberships).mockResolvedValue({ items: [], totalItems: 0, totalPages: 0, pageIndex: 1, pageSize: 10 })
})
afterEach(cleanup)
function mount() {
  const client = new QueryClient({ defaultOptions: { queries: { retry: false, staleTime: Infinity } } })
  render(<QueryClientProvider client={client}><CampaignParticipationPanel campaign={campaign} onClose={vi.fn()} /></QueryClientProvider>)
  return client
}

// Giữ điều khoản đã đọc và khóa chống lặp khi đăng ký lại sau lỗi mạng.
describe('campaign participation', () => {
  it('requires consent and preserves the idempotency key when retrying a failed join', async () => {
    vi.mocked(api.command).mockRejectedValueOnce(new Error('network error')).mockResolvedValue({ ...detail })
    mount()
    const join = await screen.findByRole('button', { name: 'Tham gia chiến dịch' })
    expect(join.hasAttribute('disabled')).toBe(true)
    fireEvent.click(screen.getByRole('checkbox'))
    fireEvent.click(join)
    await waitFor(() => expect(state.error).toHaveBeenCalled())
    fireEvent.click(join)
    await waitFor(() => expect(api.command).toHaveBeenCalledTimes(2))
    const first = vi.mocked(api.command).mock.calls[0]
    expect(first[0]).toBe(`campaigns/${campaign.id}/join`)
    expect(first[1]).toEqual(expect.objectContaining({ termsVersion: 1, idempotencyKey: expect.any(String) }))
    expect(vi.mocked(api.command).mock.calls[1]).toEqual(first)
  })

  it('withdraws consent when a newer terms version is received', async () => {
    const client = mount()
    const join = await screen.findByRole('button', { name: 'Tham gia chiến dịch' })
    fireEvent.click(screen.getByRole('checkbox'))
    expect(join.hasAttribute('disabled')).toBe(false)
    await act(async () => client.setQueryData(['campaign-participation', campaign.id], { ...detail, termsVersion: 2, termsContent: 'Terms v2' }))
    await waitFor(() => expect(join.hasAttribute('disabled')).toBe(true))
    expect((screen.getByRole('checkbox') as HTMLInputElement).checked).toBe(false)
  })

  it('shows a suspended membership without an action that could silently rejoin', async () => {
    vi.mocked(api.get).mockResolvedValue({ ...detail, membership: { id: 'm1', campaignId: campaign.id, publisherId: 'publisher', status: 'Suspended', termsVersion: 1, origin: 'Open', createdAt: '2026-01-01', rowVersion: 'm1-version' } })
    mount()
    await screen.findByText(/Quan hệ tham gia đang tạm ngưng/)
    expect(screen.queryByRole('button', { name: 'Tham gia chiến dịch' })).toBeNull()
    expect(screen.queryByRole('checkbox')).toBeNull()
    expect(api.memberships).not.toHaveBeenCalled()
  })

  it('keeps the captured configuration version and edited content after a conflict', async () => {
    state.role = 'Advertiser'
    vi.mocked(api.configure).mockRejectedValue(new Error('conflict'))
    const client = mount()
    fireEvent.click(await screen.findByRole('button', { name: 'Cấu hình điều khoản & tham gia' }))
    const input = screen.getByLabelText('Nội dung điều khoản') as HTMLTextAreaElement
    fireEvent.change(input, { target: { value: 'My unsaved terms' } })
    await act(async () => client.setQueryData(['campaign-participation', campaign.id], { ...detail, termsVersion: 2, termsContent: 'Other edit', rowVersion: 'version-two' }))
    const dialog = screen.getAllByRole('dialog').find(d => within(d).queryByRole('button', { name: 'Lưu điều khoản' }))!
    fireEvent.click(within(dialog).getByRole('button', { name: 'Lưu điều khoản' }))
    await waitFor(() => expect(api.configure).toHaveBeenCalledWith(campaign.id, expect.objectContaining({ termsContent: 'My unsaved terms', rowVersion: 'version-one' })))
    await waitFor(() => expect(state.error).toHaveBeenCalled())
    expect(input.value).toBe('My unsaved terms')
    expect(state.success).not.toHaveBeenCalled()
  })
})
