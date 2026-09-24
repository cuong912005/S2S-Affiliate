import { useContext } from 'react'

import { AuthContext } from './authContextValue'

export function useAuth() {
  const context = useContext(AuthContext)

  if (!context) {
    throw new Error('useAuth phai duoc dung ben trong AuthProvider.')
  }

  return context
}
