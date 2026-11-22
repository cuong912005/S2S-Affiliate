// @vitest-environment jsdom
import { afterEach, beforeEach, expect, it, vi } from 'vitest'
import { reportsApi } from './reportsApi'
import { reconciliationsApi } from './reconciliationsApi'
import { dashboardHttpClient, managementHttpClient } from './httpClient'

vi.mock('./httpClient', () => ({
  dashboardHttpClient: { get: vi.fn(), post: vi.fn() },
  managementHttpClient: { get: vi.fn(), post: vi.fn() },
}))

let downloads: string[]
beforeEach(() => {
  vi.clearAllMocks()
  vi.useFakeTimers()
  downloads = []
  vi.stubGlobal('URL', { createObjectURL: vi.fn(() => 'blob:export'), revokeObjectURL: vi.fn() })
  vi.spyOn(HTMLAnchorElement.prototype, 'click').mockImplementation(function (this: HTMLAnchorElement) { downloads.push(this.download) })
})
afterEach(() => { vi.runAllTimers(); vi.useRealTimers(); vi.restoreAllMocks(); vi.unstubAllGlobals() })

// Kiểm MIME và phần mở rộng thật để không lưu phản hồi lỗi hoặc sai định dạng thành tệp xuất.
it.each([
  ['xlsx', 'application/vnd.openxmlformats-officedocument.spreadsheetml.sheet'],
  ['pdf', 'application/pdf'],
  ['csv', 'text/csv; charset=utf-8'],
] as const)('downloads a report as a real %s file using its MIME type', async (format, type) => {
  vi.mocked(dashboardHttpClient.get).mockResolvedValue({ data: new Blob(['file'], { type }) })
  await reportsApi.downloadExport('task')
  expect(downloads).toEqual([`report-task.${format}`])
  expect(document.querySelectorAll('a')).toHaveLength(0)
  vi.runAllTimers()
  expect(URL.revokeObjectURL).toHaveBeenCalledWith('blob:export')
})

it.each(['xlsx', 'pdf'] as const)('requests all reconciliation results in %s format', async (format) => {
  vi.mocked(managementHttpClient.get).mockResolvedValue({ data: new Blob(['file']) })
  await reconciliationsApi.downloadResult('session', format)
  expect(managementHttpClient.get).toHaveBeenCalledWith('/api/v1/reconciliations/session/result/download', { responseType: 'blob', params: { format } })
  expect(downloads).toEqual([`reconciliation-session.${format}`])
})

it('does not save an error response as an export', async () => {
  vi.mocked(dashboardHttpClient.get).mockRejectedValue(new Error('expired'))
  await expect(reportsApi.downloadExport('expired', 'pdf')).rejects.toThrow('expired')
  expect(downloads).toEqual([])
})
