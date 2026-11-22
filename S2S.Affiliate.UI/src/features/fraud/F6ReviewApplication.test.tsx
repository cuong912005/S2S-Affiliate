// @vitest-environment jsdom
import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { cleanup, render, screen } from '@testing-library/react'
import { afterEach, expect, it, vi } from 'vitest'
import { FraudReviewResolutionPanel } from './FraudReviewResolutionPanel'
import { fraudApi, type FraudReviewCase } from '../../api/fraudApi'
vi.mock('../../api/fraudApi', () => ({ fraudApi: { getReviewApplication: vi.fn() } }))
vi.mock('../../auth/useAuth', () => ({ useAuth: () => ({ hasAnyPermission: () => false }) }))
vi.mock('antd', async original => { const actual = await original<typeof import('antd')>(); return { ...actual, App: { useApp: () => ({ message: { success: vi.fn(), error: vi.fn() } }) } } })
afterEach(cleanup)
const review: FraudReviewCase = { reviewId: 'review', evaluationId: 'evaluation', objectId: 'conversion', objectType: 'Conversion', riskScore: 90, priority: 'High', status: 'Resolved', resolution: 'Valid', dueAt: '2026-11-01T00:00:00Z', createdAt: '2026-11-01T00:00:00Z' }
// Kết luận Valid chưa chứng minh Core đã phục hồi đơn nên cần hiển thị kết quả áp dụng riêng.
it('does not present a resolved Valid label as Core Applied when the command conflicted', async () => {
  vi.mocked(fraudApi.getReviewApplication).mockResolvedValue({ commandId: 'command', resolution: 'Valid', action: 'Reopen', applicationStatus: 'Conflict', deliveryStatus: 'Acknowledged' })
  render(<QueryClientProvider client={new QueryClient()}><FraudReviewResolutionPanel review={review} /></QueryClientProvider>)
  expect(await screen.findByText('Core từ chối do dữ liệu thay đổi')).toBeTruthy()
  expect(screen.queryByText('Core đã phục hồi về chờ duyệt')).toBeNull()
})
it('hides resolution action when the actor has no dedicated permission', () => {
  render(<QueryClientProvider client={new QueryClient()}><FraudReviewResolutionPanel review={{ ...review, status: 'Open' }} /></QueryClientProvider>)
  expect(screen.queryByRole('button', { name: 'Kết luận và theo dõi áp dụng' })).toBeNull()
})
