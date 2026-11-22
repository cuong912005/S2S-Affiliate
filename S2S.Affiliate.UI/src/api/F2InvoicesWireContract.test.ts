import { beforeEach, expect, it, vi } from 'vitest'
import { managementHttpClient } from './httpClient'
import { invoicesApi } from './invoicesApi'

vi.mock('./httpClient', () => ({ managementHttpClient: { post: vi.fn() } }))
beforeEach(() => vi.clearAllMocks())

function respond(status: number | string) {
  vi.mocked(managementHttpClient.post).mockResolvedValue({ data: { success: true, data: {
    items: [{ id: 'invoice-id', status }], pageIndex: 1, pageSize: 10, totalItems: 1, totalPages: 1,
  } } })
}

// Chuẩn hóa trạng thái số và tên để UI chọn đúng thao tác dù hai phiên bản server serialize khác nhau.
it('normalizes the legacy numeric invoice status so the UI can display and select actions', async () => {
  respond(2)
  const result = await invoicesApi.search({ pageIndex: 1, pageSize: 10 })
  expect(result.items[0].status).toBe('Issued')
})

it('accepts named status from a compatible newer server', async () => {
  respond('Paid')
  const result = await invoicesApi.search({ pageIndex: 1, pageSize: 10 })
  expect(result.items[0].status).toBe('Paid')
})

it('rejects an unknown invoice state instead of selecting inappropriate actions', async () => {
  respond(99)
  await expect(invoicesApi.search({ pageIndex: 1, pageSize: 10 })).rejects.toThrow('Trạng thái hóa đơn không được hỗ trợ.')
})
