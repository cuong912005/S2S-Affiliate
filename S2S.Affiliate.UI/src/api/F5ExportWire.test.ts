import { beforeEach, expect, it, vi } from 'vitest'
import { reportsApi } from './reportsApi'
import { dashboardHttpClient } from './httpClient'
vi.mock('./httpClient', () => ({ dashboardHttpClient: { get: vi.fn(), post: vi.fn() } }))
beforeEach(() => vi.clearAllMocks())
// Kiểm cách hiểu trạng thái task vì API có thể trả enum dạng số thay vì tên.
it.each([[1, 'Pending'], [3, 'Completed'], ['Failed', 'Failed']])('normalizes export status %s without changing legacy API enums', async (status, expected) => {
  vi.mocked(dashboardHttpClient.get).mockResolvedValue({ data: { success: true, data: { taskId: 'task', reportType: 'publisher:earnings', status } } })
  expect((await reportsApi.getExportTask('task')).status).toBe(expected)
})
it('fails closed on an unknown terminal status', async () => {
  vi.mocked(dashboardHttpClient.get).mockResolvedValue({ data: { success: true, data: { taskId: 'task', status: 99 } } })
  await expect(reportsApi.getExportTask('task')).rejects.toThrow('Trạng thái')
})
