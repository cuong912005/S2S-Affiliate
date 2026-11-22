import type { PropsWithChildren } from 'react'

import { useAuth } from './useAuth'

type PermissionGuardProps = PropsWithChildren<{
  permissions: string[]
}>

// Ẩn thao tác không có quyền ngay trên UI; API vẫn chịu trách nhiệm kiểm quyền thực tế.
export function PermissionGuard({ children, permissions }: PermissionGuardProps) {
  const { hasAnyPermission } = useAuth()

  if (!hasAnyPermission(permissions)) {
    return null
  }

  return children
}
