import type { PropsWithChildren } from 'react'

import { useAuth } from './useAuth'

type PermissionGuardProps = PropsWithChildren<{
  permissions: string[]
}>

export function PermissionGuard({ children, permissions }: PermissionGuardProps) {
  const { hasAnyPermission } = useAuth()

  if (!hasAnyPermission(permissions)) {
    return null
  }

  return children
}
