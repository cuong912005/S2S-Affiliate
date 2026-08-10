import { LockOutlined, MailOutlined, SafetyOutlined } from '@ant-design/icons'
import { App, Button, Form, Input, Space, Tag } from 'antd'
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
      message.error(error instanceof Error ? error.message : 'Đăng nhập thất bại.')
    } finally {
      setIsSubmitting(false)
    }
  }

  return (
    <main className="login-page">
      <section className="login-hero">
        <Space size="small" wrap>
          <Tag color="blue">S2S Tracking</Tag>
          <Tag color="cyan">Affiliate</Tag>
          <Tag color="green">Dashboard</Tag>
        </Space>
        <h1>Quản lý click, chuyển đổi, đối soát và hoa hồng trong một bảng điều khiển.</h1>
        <p>
          Hệ thống hỗ trợ đăng nhập, lưu token, làm mới phiên và bảo vệ chức năng theo quyền người dùng.
        </p>
      </section>

      <section className="login-panel">
        <div className="login-form-wrap">
          <SafetyOutlined style={{ color: '#2563eb', fontSize: 32, marginBottom: 16 }} />
          <h2 className="login-title">Đăng nhập hệ thống</h2>
          <p className="login-caption">Sử dụng tài khoản đã có trong hệ thống quản trị.</p>

          <Form<LoginFormValue>
            layout="vertical"
            initialValues={{ email: 'admin@example.com', password: '123456' }}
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
              <Input prefix={<MailOutlined />} placeholder="admin@example.com" size="large" />
            </Form.Item>

            <Form.Item label="Mật khẩu" name="password" rules={[{ required: true, message: 'Nhập mật khẩu' }]}>
              <Input.Password prefix={<LockOutlined />} placeholder="Nhập mật khẩu" size="large" />
            </Form.Item>

            <Button type="primary" htmlType="submit" block size="large" loading={isSubmitting}>
              Đăng nhập
            </Button>
          </Form>
        </div>
      </section>
    </main>
  )
}
