import { beforeEach, describe, expect, it, vi } from 'vitest'
import { productsApi, conversionTypesApi } from './dictionariesApi'
import { managementHttpClient } from './httpClient'

vi.mock('./httpClient', () => ({ managementHttpClient: { get: vi.fn(), post: vi.fn(), put: vi.fn(), delete: vi.fn() } }))
beforeEach(() => vi.clearAllMocks())
const request = { sku: 'SKU', code: 'purchase', name: 'Danh mục', unitPrice: 0, category: 'Sales', attributionWindowDays: 30, currency: 'VND', isActive: true }

describe.each([
  { api: productsApi, path: '/api/v1/dictionaries/products' },
  { api: conversionTypesApi, path: '/api/v1/dictionaries/conversion-types' },
])('$path wire contract', ({ api, path }) => {
  it('sends search filters and reads detail from the management API', async () => {
    vi.mocked(managementHttpClient.post).mockResolvedValue({ data: { success: true, data: { items: [] } } })
    const filter = { pageIndex: 2, pageSize: 20 }
    await api.search(filter)
    expect(managementHttpClient.post).toHaveBeenCalledWith(`${path}/search`, filter)
    vi.mocked(managementHttpClient.get).mockResolvedValue({ data: { success: true, data: { id: 'id' } } })
    expect(await api.get('id')).toEqual({ id: 'id' })
    expect(managementHttpClient.get).toHaveBeenCalledWith(`${path}/id`)
  })
  it('accepts null data for writes and includes the update/delete versions', async () => {
    vi.mocked(managementHttpClient.post).mockResolvedValue({ data: { success: true, data: { id: 'new' } } })
    expect(await api.create(request)).toEqual({ id: 'new' })
    expect(managementHttpClient.post).toHaveBeenCalledWith(path, request)
    vi.mocked(managementHttpClient.put).mockResolvedValue({ data: { success: true, data: null } })
    await api.update('id', { ...request, rowVersion: 'version+/=' })
    expect(managementHttpClient.put).toHaveBeenCalledWith(`${path}/id`, { ...request, rowVersion: 'version+/=' })
    vi.mocked(managementHttpClient.delete).mockResolvedValue({ data: { success: true, data: null } })
    await api.remove('id', 'version+/=')
    expect(managementHttpClient.delete).toHaveBeenCalledWith(`${path}/id`, { params: { rowVersion: 'version+/=' } })
  })
  it('rejects unsuccessful envelopes even with an HTTP success status', async () => {
    const failed = { data: { success: false, data: null, errorCode: 'concurrency_conflict' } }
    vi.mocked(managementHttpClient.put).mockResolvedValue(failed)
    vi.mocked(managementHttpClient.delete).mockResolvedValue(failed)
    await expect(api.update('id', { ...request, rowVersion: 'old' })).rejects.toThrow('Thay đổi của bạn chưa được lưu')
    await expect(api.remove('id', 'old')).rejects.toThrow('Thay đổi của bạn chưa được lưu')
  })
})
