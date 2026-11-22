// Phiên bản được giữ cùng dữ liệu đọc để các lệnh ghi có thể phát hiện xung đột.
export type Versioned = { rowVersion: string }

export type ApiResponse<T> = {
  success: boolean
  data: T | null
  errorCode?: string | null
  message?: string | null
}

export type PagedResult<T> = {
  items: T[]
  pageIndex: number
  pageSize: number
  totalItems: number
  totalPages: number
}

export type QueryFilter = {
  pageIndex: number
  pageSize: number
  search?: string
  conditions?: Array<{
    field: string
    operator: string
    value: unknown
  }>
  sorts?: Array<{
    field: string
    direction: 'Asc' | 'Desc'
  }>
}
