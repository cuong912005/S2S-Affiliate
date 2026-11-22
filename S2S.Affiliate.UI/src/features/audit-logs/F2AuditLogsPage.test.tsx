// @vitest-environment jsdom
import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { cleanup, fireEvent, render, screen, waitFor } from '@testing-library/react'
import { afterEach, beforeAll, beforeEach, expect, it, vi } from 'vitest'
import { auditLogsApi, type AuditLogView } from '../../api/auditLogsApi'
import { AuditLogsPage } from './AuditLogsPage'

vi.mock('../../api/auditLogsApi', () => ({ auditLogsApi: { search: vi.fn(), getById: vi.fn() } }))
vi.mock('../../auth/useAuth', () => ({ useAuth: () => ({ currentUser: { userId: 'admin' } }) }))
beforeAll(() => {
  vi.stubGlobal('ResizeObserver', class { observe = vi.fn(); unobserve = vi.fn(); disconnect = vi.fn() })
  Object.defineProperty(window, 'matchMedia', { writable: true, value: vi.fn().mockImplementation(() => ({
    matches: false, addListener: vi.fn(), removeListener: vi.fn(), addEventListener: vi.fn(), removeEventListener: vi.fn(),
  })) })
  const getComputedStyle = window.getComputedStyle
  vi.spyOn(window, 'getComputedStyle').mockImplementation((element) => getComputedStyle(element))
})
const log: AuditLogView = { id: 'audit-id', actorId: 'actor-id', actorRole: 'Admin', action: 'approve', objectType: 'ConversionEntity',
  objectId: 'conversion-id', correlationId: 'correlation-id', createdAt: '2026-11-01T01:00:00Z' }
beforeEach(() => {
  vi.clearAllMocks()
  vi.mocked(auditLogsApi.search).mockResolvedValue({ items: [log], pageIndex: 1, pageSize: 10, totalItems: 1, totalPages: 1 })
  vi.mocked(auditLogsApi.getById).mockResolvedValue({ log, before: { status: 'Pending' }, after: { status: 'Approved', commissionAmount: 100 }, payloadIsRedacted: true })
})
afterEach(cleanup)
function show() { const client = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  render(<QueryClientProvider client={client}><AuditLogsPage /></QueryClientProvider>) }

// Kiểm mốc cuối ngày và snapshot đã lọc để audit không mất dòng hoặc lộ payload nội bộ.
it('shows real audit actor/action/correlation and safe before/after detail', async () => {
  show()
  expect(await screen.findByText('actor-id')).toBeTruthy()
  expect(screen.getByText('approve')).toBeTruthy()
  expect(screen.getByText('correlation-id')).toBeTruthy()
  expect(screen.queryByText('Lượt nhấp trong kỳ')).toBeNull()
  fireEvent.click(screen.getByRole('button', { name: /Xem thay đổi/ }))
  expect(await screen.findByText('Trước thay đổi')).toBeTruthy()
  expect(await screen.findByText(/"commissionAmount": 100/)).toBeTruthy()
  expect(auditLogsApi.getById).toHaveBeenCalledWith('audit-id')
})

it('filters by action while using an exclusive end date', async () => {
  show()
  await screen.findByText('actor-id')
  fireEvent.change(screen.getByRole('textbox', { name: 'Lọc thao tác' }), { target: { value: 'reject' } })
  await waitFor(() => expect(auditLogsApi.search).toHaveBeenLastCalledWith(expect.objectContaining({ conditions: expect.arrayContaining([
    expect.objectContaining({ field: 'createdAt', operator: 'LessThan' }), { field: 'action', operator: 'Equal', value: 'reject' },
  ]) })))
})
