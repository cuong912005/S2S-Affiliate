// @vitest-environment jsdom
import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { act, cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react'
import { AxiosError } from 'axios'
import { MemoryRouter, Route, Routes } from 'react-router-dom'
import { afterEach, beforeAll, beforeEach, describe, expect, it, vi } from 'vitest'

import { productsApi, conversionTypesApi } from '../../api/dictionariesApi'
import { RequirePermission } from '../../auth/RequirePermission'
import { ProductsPage } from './ProductsPage'
import { ConversionTypesPage } from './ConversionTypesPage'

const state = vi.hoisted(() => ({ permissions: [] as string[], role: 'Advertiser', success: vi.fn(), error: vi.fn() }))
vi.mock('../../api/dictionariesApi', () => ({
  productsApi: { search: vi.fn(), get: vi.fn(), create: vi.fn(), update: vi.fn(), remove: vi.fn() },
  conversionTypesApi: { search: vi.fn(), get: vi.fn(), create: vi.fn(), update: vi.fn(), remove: vi.fn() },
}))
vi.mock('../../auth/useAuth', () => ({ useAuth: () => ({
  currentUser: { role: state.role },
  hasAnyPermission: (permissions: string[]) => permissions.some((p) => state.permissions.includes(p)),
}) }))
vi.mock('antd', async (original) => ({ ...await original<typeof import('antd')>(), App: { useApp: () => ({ message: state }) } }))

const entry = {
  id: 'entry-1', advertiserId: 'owner-1', rowVersion: 'version-1', createdAt: '2026-11-24T00:00:00Z',
  sku: 'SKU-1', code: 'purchase', name: 'Danh mục gốc', category: 'Mua hàng', description: 'Mô tả gốc',
  unitPrice: 125000, currency: 'VND', imageUrl: null, productUrl: null,
  attributionWindowDays: 30, defaultValue: 50000, isActive: true,
}
const page = { items: [entry], pageIndex: 1, pageSize: 10, totalItems: 1, totalPages: 1 }
const cases = [
  { resource: 'products', Page: ProductsPage, api: productsApi, nameLabel: 'Tên sản phẩm', codeLabel: 'SKU', singular: 'sản phẩm' },
  { resource: 'conversion-types', Page: ConversionTypesPage, api: conversionTypesApi, nameLabel: 'Tên loại chuyển đổi', codeLabel: 'Mã loại chuyển đổi', singular: 'loại chuyển đổi' },
]
beforeAll(() => {
  vi.stubGlobal('ResizeObserver', class { observe = vi.fn(); unobserve = vi.fn(); disconnect = vi.fn() })
  Object.defineProperty(window, 'matchMedia', { writable: true, value: vi.fn(() => ({ matches: false, addListener: vi.fn(), removeListener: vi.fn(), addEventListener: vi.fn(), removeEventListener: vi.fn() })) })
  const computed = window.getComputedStyle
  vi.spyOn(window, 'getComputedStyle').mockImplementation((element) => computed(element))
})
beforeEach(() => {
  vi.clearAllMocks()
  state.role = 'Advertiser'
  state.permissions = cases.flatMap(({ resource }) => ['read', 'create', 'update', 'delete'].map((action) => `${resource}.${action}`))
  for (const { api } of cases) {
    vi.mocked(api.search).mockResolvedValue(page)
    vi.mocked(api.get).mockResolvedValue(entry)
    vi.mocked(api.create).mockResolvedValue({ id: 'new-id' })
    vi.mocked(api.update).mockResolvedValue(undefined)
    vi.mocked(api.remove).mockResolvedValue(undefined)
  }
})
afterEach(cleanup)
function mount(Page: typeof ProductsPage) {
  const client = new QueryClient({ defaultOptions: { queries: { retry: false, staleTime: Infinity } } })
  render(<QueryClientProvider client={client}><Page /></QueryClientProvider>)
  return client
}
function conflict() {
  const error = new AxiosError('Conflict')
  error.response = { status: 409, data: { errorCode: 'concurrency_conflict' } } as NonNullable<AxiosError['response']>
  return error
}

describe.each(cases)('$resource management', ({ resource, Page, api, nameLabel, codeLabel, singular }) => {
  it('searches and filters on the server and loads scoped details', async () => {
    mount(Page)
    await screen.findByText(entry.name)
    const search = screen.getByRole('searchbox', { name: 'Tìm kiếm danh mục' })
    fireEvent.change(search, { target: { value: 'SKU' } })
    fireEvent.keyDown(search, { key: 'Enter', code: 'Enter' })
    await waitFor(() => expect(api.search).toHaveBeenLastCalledWith(expect.objectContaining({ search: 'SKU', pageIndex: 1 })))
    fireEvent.mouseDown(screen.getByRole('combobox', { name: 'Lọc trạng thái' }))
    fireEvent.click(await screen.findByTitle('Ngừng hoạt động'))
    await waitFor(() => expect(api.search).toHaveBeenLastCalledWith(expect.objectContaining({ conditions: [{ field: 'isActive', operator: 'Equal', value: false }] })))
    fireEvent.click(await screen.findByRole('button', { name: /Chi tiết/ }))
    await waitFor(() => expect(api.get).toHaveBeenCalledWith(entry.id))
    expect(await screen.findByText(entry.description)).toBeTruthy()
  })

  it('creates with validated fields and never submits owner or version from the form', async () => {
    mount(Page)
    fireEvent.click(screen.getByRole('button', { name: `plus Thêm ${singular}` }))
    const dialog = await screen.findByRole('dialog')
    fireEvent.click(within(dialog).getByRole('button', { name: 'Lưu thay đổi' }))
    expect(await within(dialog).findByText(`Nhập ${resource === 'products' ? 'mã SKU' : 'mã loại chuyển đổi'}.`)).toBeTruthy()
    expect(api.create).not.toHaveBeenCalled()
    fireEvent.change(within(dialog).getByLabelText(nameLabel), { target: { value: ' Danh mục mới ' } })
    fireEvent.change(within(dialog).getByLabelText(codeLabel), { target: { value: ' NEW-1 ' } })
    if (resource === 'conversion-types') fireEvent.change(within(dialog).getByLabelText('Nhóm chuyển đổi'), { target: { value: 'Mua hàng' } })
    fireEvent.click(within(dialog).getByRole('button', { name: 'Lưu thay đổi' }))
    await waitFor(() => expect(api.create).toHaveBeenCalledTimes(1))
    const request = vi.mocked(api.create).mock.calls[0][0]
    expect(request).toMatchObject({ name: 'Danh mục mới', isActive: true })
    expect(request).not.toHaveProperty('advertiserId')
    expect(request).not.toHaveProperty('rowVersion')
    expect(request).toHaveProperty(resource === 'products' ? 'sku' : 'code', resource === 'products' ? 'NEW-1' : 'new-1')
    await waitFor(() => expect(state.success).toHaveBeenCalled())
  })

  it('keeps unsaved content and its version after a conflict despite a background refresh', async () => {
    vi.mocked(api.update).mockRejectedValue(conflict())
    const client = mount(Page)
    fireEvent.click(await screen.findByRole('button', { name: /Sửa/ }))
    const dialog = await screen.findByRole('dialog')
    const name = within(dialog).getByLabelText(nameLabel) as HTMLInputElement
    fireEvent.change(name, { target: { value: 'Thay đổi chưa lưu' } })
    await act(async () => { client.setQueriesData({ queryKey: [resource, 'list'] }, { ...page, items: [{ ...entry, rowVersion: 'version-2', name: 'Phiên khác' }] }) })
    fireEvent.click(within(dialog).getByRole('button', { name: 'Lưu thay đổi' }))
    await waitFor(() => expect(api.update).toHaveBeenCalledWith(entry.id, expect.objectContaining({ rowVersion: 'version-1', name: 'Thay đổi chưa lưu' })))
    await waitFor(() => expect(state.error).toHaveBeenCalledWith(expect.stringContaining('Thay đổi của bạn chưa được lưu')))
    expect(name.value).toBe('Thay đổi chưa lưu')
    expect(screen.getByRole('dialog')).toBe(dialog)
    expect(state.success).not.toHaveBeenCalled()
  })

  it('requires confirmation and sends the deletion snapshot version', async () => {
    const client = mount(Page)
    fireEvent.click(await screen.findByRole('button', { name: /Xóa/ }))
    expect(api.remove).not.toHaveBeenCalled()
    const dialog = await screen.findByRole('dialog')
    await act(async () => { client.setQueriesData({ queryKey: [resource, 'list'] }, { ...page, items: [{ ...entry, rowVersion: 'version-2' }] }) })
    fireEvent.click(within(dialog).getByRole('button', { name: 'Xóa' }))
    await waitFor(() => expect(api.remove).toHaveBeenCalledWith(entry.id, 'version-1'))
    await waitFor(() => expect(state.success).toHaveBeenCalled())
  })

  it('hides write actions for a read-only session', async () => {
    state.permissions = [`${resource}.read`]
    mount(Page)
    await screen.findByText(entry.name)
    expect(screen.queryByRole('button', { name: /Thêm|Sửa|Xóa/ })).toBeNull()
    expect(screen.getByRole('button', { name: /Chi tiết/ })).toBeTruthy()
  })
})

it('shows owner information to Admin', async () => {
  state.role = 'Admin'
  mount(ProductsPage)
  expect(await screen.findByText(entry.advertiserId)).toBeTruthy()
})

it.each(cases)('blocks direct access to $resource without read permission', async ({ resource, Page }) => {
  state.permissions = []
  render(<MemoryRouter initialEntries={['/catalog']}><Routes>
    <Route path="/catalog" element={<RequirePermission permissions={[`${resource}.read`]}><Page /></RequirePermission>} />
    <Route path="/403" element={<p>Không có quyền</p>} />
  </Routes></MemoryRouter>)
  expect(await screen.findByText('Không có quyền')).toBeTruthy()
  expect(productsApi.search).not.toHaveBeenCalled()
  expect(conversionTypesApi.search).not.toHaveBeenCalled()
})
