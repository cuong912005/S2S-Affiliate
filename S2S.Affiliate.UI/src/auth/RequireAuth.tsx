import { Spin } from 'antd'
import type { PropsWithChildren } from 'react'
import { Navigate, useLocation } from 'react-router-dom'

import { appRoutes } from '../shared/constants/routes'
import { useAuth } from './useAuth'

// Chờ xác minh phiên rồi mới chuyển hướng để lần tải lại trang không làm mất vị trí đang xem.
export function RequireAuth({ children }: PropsWithChildren) {
  const location = useLocation()
  const { isAuthenticated, status } = useAuth()

  if (status === 'loading') {
    return (
      <div className="full-page-state">
        <Spin size="large" />
      </div>
    )
  }

  if (!isAuthenticated) {
    return <Navigate to={appRoutes.login} state={{ from: location }} replace />
  }

  return children
}
