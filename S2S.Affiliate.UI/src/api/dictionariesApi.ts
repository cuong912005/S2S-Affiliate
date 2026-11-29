import type { ApiResponse, PagedResult, QueryFilter, Versioned } from '../shared/types/api'
import { ensureApiSuccess, unwrapApiResponse } from './apiResponse'
import { managementHttpClient } from './httpClient'

export type ProductRequest = {
  sku: string
  name: string
  description?: string | null
  category?: string | null
  unitPrice: number
  currency: string
  imageUrl?: string | null
  productUrl?: string | null
  isActive: boolean
}

export type ConversionTypeRequest = {
  code: string
  name: string
  description?: string | null
  category: string
  attributionWindowDays: number
  defaultValue?: number | null
  currency?: string | null
  isActive: boolean
}

export type DictionaryEntry = Versioned & {
  id: string
  advertiserId: string
  createdAt: string
  updatedAt?: string | null
}

export type ProductView = ProductRequest & DictionaryEntry
export type ConversionTypeView = ConversionTypeRequest & DictionaryEntry

function dictionaryApi<TRequest, TView>(path: string) {
  return {
    async search(filter: QueryFilter) {
      const response = await managementHttpClient.post<ApiResponse<PagedResult<TView>>>(`${path}/search`, filter)
      return unwrapApiResponse(response.data, 'Không thể tải danh mục.')
    },
    async get(id: string) {
      const response = await managementHttpClient.get<ApiResponse<TView>>(`${path}/${id}`)
      return unwrapApiResponse(response.data, 'Không thể tải chi tiết danh mục.')
    },
    async create(request: TRequest) {
      const response = await managementHttpClient.post<ApiResponse<{ id: string }>>(path, request)
      return unwrapApiResponse(response.data, 'Không thể thêm danh mục.')
    },
    async update(id: string, request: TRequest & Versioned) {
      const response = await managementHttpClient.put<ApiResponse<null>>(`${path}/${id}`, request)
      ensureApiSuccess(response.data, 'Không thể cập nhật danh mục.')
    },
    async remove(id: string, rowVersion: string) {
      const response = await managementHttpClient.delete<ApiResponse<null>>(`${path}/${id}`, { params: { rowVersion } })
      ensureApiSuccess(response.data, 'Không thể xóa danh mục.')
    },
  }
}

export const productsApi = dictionaryApi<ProductRequest, ProductView>('/api/v1/dictionaries/products')
export const conversionTypesApi = dictionaryApi<ConversionTypeRequest, ConversionTypeView>('/api/v1/dictionaries/conversion-types')
