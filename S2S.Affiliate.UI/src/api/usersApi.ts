import type { SystemRole } from '../auth/authTypes'
import type { ApiResponse, PagedResult, QueryFilter } from '../shared/types/api'
import { unwrapApiResponse } from './apiResponse'
import { managementHttpClient } from './httpClient'

export type UserStatus = 'Active' | 'Locked' | 'Deleted'

export type CreateUserRequest = {
  email: string
  password: string
  role: SystemRole
  displayName?: string | null
}

export type UpdateUserRequest = {
  displayName?: string | null
  status: UserStatus
}

export type UpdateUserRolesRequest = {
  role: SystemRole
}

export type UserView = {
  id: string
  email: string
  displayName?: string | null
  role: SystemRole
  status: UserStatus
  failedLoginCount: number
  lockedUntil?: string | null
  createdAt: string
}

export const usersApi = {
  async search(filter: QueryFilter) {
    const response = await managementHttpClient.post<ApiResponse<PagedResult<UserView>>>('/api/v1/users/search', filter)
    return unwrapApiResponse(response.data, 'Không thể tải danh sách người dùng.')
  },

  async create(request: CreateUserRequest) {
    const response = await managementHttpClient.post<ApiResponse<{ id: string }>>('/api/v1/users', request)
    return unwrapApiResponse(response.data, 'Không thể tạo người dùng.')
  },

  async update(id: string, request: UpdateUserRequest) {
    const response = await managementHttpClient.put<ApiResponse<null>>(`/api/v1/users/${id}`, request)
    return unwrapApiResponse(response.data, 'Không thể cập nhật người dùng.')
  },

  async changeRole(id: string, request: UpdateUserRolesRequest) {
    const response = await managementHttpClient.post<ApiResponse<null>>(`/api/v1/users/${id}/change-role`, request)
    return unwrapApiResponse(response.data, 'Không thể đổi vai trò người dùng.')
  },

  async lock(id: string) {
    const response = await managementHttpClient.post<ApiResponse<null>>(`/api/v1/users/${id}/lock`)
    return unwrapApiResponse(response.data, 'Không thể khóa tài khoản.')
  },

  async unlock(id: string) {
    const response = await managementHttpClient.post<ApiResponse<null>>(`/api/v1/users/${id}/unlock`)
    return unwrapApiResponse(response.data, 'Không thể mở khóa tài khoản.')
  },
}
