import axios, { type AxiosError, type InternalAxiosRequestConfig } from 'axios'

import { tokenStorage } from '../auth/tokenStorage'
import { apiConfig } from './apiConfig'

export const managementHttpClient = axios.create({
  baseURL: apiConfig.managementApiUrl,
  headers: {
    'Content-Type': 'application/json',
  },
})

export const dashboardHttpClient = axios.create({
  baseURL: apiConfig.dashboardApiUrl,
  headers: {
    'Content-Type': 'application/json',
  },
})

export const fraudHttpClient = axios.create({
  baseURL: apiConfig.fraudApiUrl,
  headers: {
    'Content-Type': 'application/json',
  },
})

export const notificationHttpClient = axios.create({
  baseURL: apiConfig.notificationApiUrl,
  headers: {
    'Content-Type': 'application/json',
  },
})

type RetriableRequestConfig = InternalAxiosRequestConfig & {
  _retry?: boolean
}

let refreshPromise: Promise<string | null> | null = null

function attachAccessToken(config: InternalAxiosRequestConfig) {
  const accessToken = tokenStorage.getAccessToken()

  if (accessToken) {
    config.headers.Authorization = `Bearer ${accessToken}`
  }

  return config
}

// Chia sẻ một promise refresh để nhiều lỗi 401 đồng thời không tiêu thụ token xoay vòng nhiều lần.
async function refreshAccessToken() {
  const refreshToken = tokenStorage.getRefreshToken()

  if (!refreshToken) {
    return null
  }

  refreshPromise ??= axios
    .post(`${apiConfig.managementApiUrl}/api/v1/auth/refresh`, { refreshToken })
    .then((response) => {
      const data = response.data?.data

      if (!response.data?.success || !data?.accessToken) {
        tokenStorage.clear()
        return null
      }

      tokenStorage.saveTokens(data)
      return data.accessToken as string
    })
    .catch(() => {
      tokenStorage.clear()
      return null
    })
    .finally(() => {
      refreshPromise = null
    })

  return refreshPromise
}

// Mỗi request chỉ retry một lần để token lỗi không tạo vòng lặp refresh vô hạn.
function registerAuthInterceptor(client: typeof managementHttpClient) {
  client.interceptors.request.use(attachAccessToken)
  client.interceptors.response.use(
    (response) => response,
    async (error: AxiosError) => {
      const originalRequest = error.config as RetriableRequestConfig | undefined

      if (error.response?.status !== 401 || !originalRequest || originalRequest._retry) {
        return Promise.reject(error)
      }

      originalRequest._retry = true
      const accessToken = await refreshAccessToken()

      if (!accessToken) {
        return Promise.reject(error)
      }

      originalRequest.headers.Authorization = `Bearer ${accessToken}`
      return client(originalRequest)
    },
  )
}

registerAuthInterceptor(managementHttpClient)
registerAuthInterceptor(dashboardHttpClient)
registerAuthInterceptor(fraudHttpClient)
registerAuthInterceptor(notificationHttpClient)
