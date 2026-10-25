import { errorMessage } from '../../shared/utils/errors'
import { CheckCircleOutlined, LockOutlined, MailOutlined, SafetyOutlined } from '@ant-design/icons'
import { App, Button, Form, Input } from 'antd'
import { useEffect, useState } from 'react'
import { useLocation, useNavigate } from 'react-router-dom'

import { useAuth } from '../../auth/useAuth'
import { appRoutes } from '../../shared/constants/routes'

type LoginFormValue = {
  email: string
  password: string
}

export function LoginPage() {
  const navigate = useNavigate()
  const location = useLocation()
  const { message } = App.useApp()
  const { isAuthenticated, login } = useAuth()
  const [isSubmitting, setIsSubmitting] = useState(false)
  const redirectTo = (location.state as { from?: { pathname?: string } } | null)?.from?.pathname ?? appRoutes.dashboard

  useEffect(() => {
    if (isAuthenticated) {
      navigate(appRoutes.dashboard, { replace: true })
    }
  }, [isAuthenticated, navigate])

  const handleFinish = async (values: LoginFormValue) => {
    setIsSubmitting(true)

    try {
      await login(values)
      message.success('Đăng nhập thành công.')
      navigate(redirectTo, { replace: true })
    } catch (error) {
      message.error(errorMessage(error, 'Đăng nhập thất bại.'))
    } finally {
      setIsSubmitting(false)
    }
  }

  return (
    <main className="login-page">
      <section className="login-hero">
        <div className="login-brand"><span className="app-logo-mark">S2S</span>Affiliate</div>
        <h1>Mọi kết quả tiếp thị.<br />Một góc nhìn rõ ràng.</h1>
        <p>
          Theo dõi chuyển đổi, quản lý chiến dịch và đối soát hoa hồng trong một không gian làm việc thống nhất.
        </p>
        <div className="login-benefits"><span><CheckCircleOutlined />Báo cáo trực quan</span><span><CheckCircleOutlined />Đối soát thuận tiện</span><span><CheckCircleOutlined />Kiểm soát gian lận</span></div>
      </section>

      <section className="login-panel">
        <div className="login-form-wrap">
          <SafetyOutlined style={{ color: '#0f766e', fontSize: 32, marginBottom: 24 }} />
          <h2 className="login-title">Đăng nhập hệ thống</h2>
          <p className="login-caption">Sử dụng tài khoản đã có trong hệ thống quản trị.</p>

          <Form<LoginFormValue>
            layout="vertical"
            onFinish={handleFinish}
          >
            <Form.Item
              label="Email"
              name="email"
              rules={[
                { required: true, message: 'Nhập email' },
                { type: 'email', message: 'Email không hợp lệ' },
              ]}
            >
              <Input prefix={<MailOutlined />} placeholder="Nhập địa chỉ email" autoComplete="username" size="large" />
            </Form.Item>

            <Form.Item label="Mật khẩu" name="password" rules={[{ required: true, message: 'Nhập mật khẩu' }]}>
              <Input.Password prefix={<LockOutlined />} placeholder="Nhập mật khẩu" autoComplete="current-password" size="large" />
            </Form.Item>

            <Button type="primary" htmlType="submit" block size="large" loading={isSubmitting}>
              Đăng nhập
            </Button>
          </Form>
          <p className="login-security"><LockOutlined /> Chỉ người dùng được cấp quyền mới có thể truy cập.</p>
        </div>
      </section>
    </main>
  )
}
