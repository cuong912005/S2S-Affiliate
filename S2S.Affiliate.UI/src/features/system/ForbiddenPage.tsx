import { LockOutlined } from '@ant-design/icons'
import { Button, Result } from 'antd'
import { useNavigate } from 'react-router-dom'

import { appRoutes } from '../../shared/constants/routes'

// Đưa người dùng về tổng quan khi thiếu quyền để không giữ họ ở route không thể sử dụng.
export function ForbiddenPage() {
  const navigate = useNavigate()

  return (
    <Result
      icon={<LockOutlined />}
      status="403"
      title="Không có quyền truy cập"
      subTitle="Tài khoản hiện tại chưa có quyền xem chức năng này."
      extra={
        <Button type="primary" onClick={() => navigate(appRoutes.dashboard)}>
          Về tổng quan
        </Button>
      }
    />
  )
}
