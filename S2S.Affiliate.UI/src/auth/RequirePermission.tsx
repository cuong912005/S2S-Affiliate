import type { PropsWithChildren } from 'react'
import { Navigate } from 'react-router-dom'

import { appRoutes } from '../shared/constants/routes'
import { useAuth } from './useAuth'

type RequirePermissionProps = PropsWithChildren<{
  permissions: string[]
}>

// Kiểm quyền ở route để URL nhập trực tiếp không bỏ qua điều kiện hiển thị menu.
export function RequirePermission({ children, permissions }: RequirePermissionProps) {
  const { hasAnyPermission } = useAuth()

  if (!hasAnyPermission(permissions)) {
    return <Navigate to={appRoutes.forbidden} replace />
  }

  return children
}
