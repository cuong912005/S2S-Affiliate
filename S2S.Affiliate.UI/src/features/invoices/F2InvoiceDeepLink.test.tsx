// @vitest-environment jsdom
import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { cleanup, fireEvent, render, screen, waitFor } from '@testing-library/react'
import { MemoryRouter } from 'react-router-dom'
import { afterEach, beforeAll, beforeEach, expect, it, vi } from 'vitest'
import { invoicesApi } from '../../api/invoicesApi'
import { usersApi } from '../../api/usersApi'
import { InvoicesPage } from './InvoicesPage'

vi.mock('../../api/invoicesApi', () => ({ invoicesApi: { search: vi.fn(), getLines: vi.fn(), generate: vi.fn(), issue: vi.fn(), markPaid: vi.fn(), cancel: vi.fn(), download: vi.fn() } }))
vi.mock('../../api/usersApi', () => ({ usersApi: { search: vi.fn() } }))
vi.mock('../../auth/useAuth', () => ({ useAuth: () => ({ currentUser: { userId: 'publisher' },
  hasPermission: (permission: string) => permission === 'invoices.read',
  hasAnyPermission: (permissions: string[]) => permissions.includes('invoices.read') }) }))
vi.mock('antd', async (importOriginal) => {
  const antd = await importOriginal<typeof import('antd')>()
  return { ...antd, App: { useApp: () => ({ message: { success: vi.fn(), error: vi.fn() } }) } }
})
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
  vi.mocked(invoicesApi.search).mockResolvedValue({ items: [], pageIndex: 1, pageSize: 10, totalItems: 0, totalPages: 0 })
})
afterEach(cleanup)
function show(invoiceId: string) {
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } })
  render(<QueryClientProvider client={client}><MemoryRouter initialEntries={[`/invoices?invoiceId=${invoiceId}`]}><InvoicesPage /></MemoryRouter></QueryClientProvider>)
}

// Deep link phải kiểm mã và quyền để thông báo không mở nhầm hóa đơn ngoài phạm vi người xem.
it('applies the exact invoice deep-link filter, allows clearing it, and avoids unauthorized user lookup', async () => {
  const invoiceId = 'bf14c7ac-dc6c-4dfe-9f5b-04b0ea9bd78d'
  show(invoiceId)
  await waitFor(() => expect(invoicesApi.search).toHaveBeenCalledWith(expect.objectContaining({
    conditions: [{ field: 'id', operator: 'Equal', value: invoiceId }],
  })))
  expect(usersApi.search).not.toHaveBeenCalled()
  expect(screen.queryByRole('combobox', { name: 'Nhà phân phối' })).toBeNull()
  fireEvent.click(screen.getByRole('button', { name: 'Bỏ lọc hóa đơn' }))
  await waitFor(() => expect(invoicesApi.search).toHaveBeenLastCalledWith(expect.objectContaining({ conditions: [], pageIndex: 1 })))
  expect(screen.queryByText('Đang lọc theo hóa đơn được liên kết')).toBeNull()
})

it('does not silently broaden an invalid invoice deep-link to all invoices', async () => {
  show('invalid-invoice-id')
  expect(await screen.findByText('Mã hóa đơn trong liên kết không hợp lệ')).toBeTruthy()
  expect(invoicesApi.search).not.toHaveBeenCalled()
  fireEvent.click(screen.getByRole('button', { name: 'Bỏ lọc hóa đơn' }))
  await waitFor(() => expect(invoicesApi.search).toHaveBeenCalledWith(expect.objectContaining({ conditions: [] })))
  expect(usersApi.search).not.toHaveBeenCalled()
})
