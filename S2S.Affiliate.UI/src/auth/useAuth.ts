import { useContext } from 'react'

import { AuthContext } from './authContextValue'

// Báo lỗi khi thiếu provider để lỗi cấu hình cây component không bị hiểu nhầm là chưa đăng nhập.
export function useAuth() {
  const context = useContext(AuthContext)

  if (!context) {
    throw new Error('useAuth phai duoc dung ben trong AuthProvider.')
  }

  return context
}
