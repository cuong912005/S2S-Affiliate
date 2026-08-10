import type { ApiResponse, PagedResult, QueryFilter } from '../shared/types/api'
import { unwrapApiResponse } from './apiResponse'
import { managementHttpClient } from './httpClient'

export type TrackingLinkStatus = 'Active' | 'Disabled'

export type CreateTrackingLinkRequest = {
  campaignId: string
  source?: string | null
  subId?: string | null
}

export type UpdateTrackingLinkRequest = {
  source?: string | null
  subId?: string | null
  status: TrackingLinkStatus
}

export type TrackingLinkView = {
  id: string
  campaignId: string
  publisherId: string
  trackingCode: string
  url: string
  source?: string | null
  status: TrackingLinkStatus
  createdAt: string
}

export const trackingLinksApi = {
  async search(filter: QueryFilter) {
    const response = await managementHttpClient.post<ApiResponse<PagedResult<TrackingLinkView>>>(
      '/api/v1/tracking-links/search',
      filter,
    )
    return unwrapApiResponse(response.data, 'Không thể tải danh sách liên kết theo dõi.')
  },

  async create(request: CreateTrackingLinkRequest) {
    const response = await managementHttpClient.post<ApiResponse<{ id: string }>>('/api/v1/tracking-links', request)
    return unwrapApiResponse(response.data, 'Không thể tạo liên kết theo dõi.')
  },

  async update(id: string, request: UpdateTrackingLinkRequest) {
    const response = await managementHttpClient.put<ApiResponse<null>>(`/api/v1/tracking-links/${id}`, request)
    return unwrapApiResponse(response.data, 'Không thể cập nhật liên kết theo dõi.')
  },

  async disable(id: string) {
    const response = await managementHttpClient.post<ApiResponse<null>>(`/api/v1/tracking-links/${id}/disable`)
    return unwrapApiResponse(response.data, 'Không thể tắt liên kết theo dõi.')
  },
}
