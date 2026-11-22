import { errorMessage } from '../../shared/utils/errors'
import { CheckCircleOutlined, GoogleOutlined, LockOutlined, MailOutlined, ReloadOutlined, SafetyOutlined } from '@ant-design/icons'
import { Alert, App, Button, Divider, Form, Input } from 'antd'
import { useQuery } from '@tanstack/react-query'
import { useEffect, useState } from 'react'
import { useLocation, useNavigate } from 'react-router-dom'

import { useAuth } from '../../auth/useAuth'
import { appRoutes } from '../../shared/constants/routes'
import { authApi } from '../../api/authApi'
import { beginGoogleOAuth } from '../../auth/googleOAuth'

type LoginFormValue = {
  email: string
  password: string
  captchaAnswer: string
}

// Giữ đích điều hướng trước đăng nhập để người dùng quay lại chức năng đang cần truy cập.
export function LoginPage() {
  const navigate = useNavigate()
  const location = useLocation()
  const { message } = App.useApp()
  const { isAuthenticated, login } = useAuth()
  const [form] = Form.useForm<LoginFormValue>()
  const [isSubmitting, setIsSubmitting] = useState(false)
  const [oauthPending, setOAuthPending] = useState(false)
  const providers = useQuery({ queryKey: ['oauth-providers'], queryFn: authApi.oauthProviders, retry: false })
  const captcha = useQuery({
    queryKey: ['login-captcha'], queryFn: authApi.loginCaptcha, retry: false,
    staleTime: Infinity, gcTime: 0, refetchOnWindowFocus: false, refetchOnReconnect: false,
  })
  const { data: captchaData, refetch: refetchCaptcha } = captcha
  const refreshCaptcha = () => {
    form.resetFields(['captchaAnswer'])
    void captcha.refetch()
  }
  const redirectTo = (location.state as { from?: { pathname?: string } } | null)?.from?.pathname ?? appRoutes.dashboard

  useEffect(() => {
    if (isAuthenticated) {
      navigate(appRoutes.dashboard, { replace: true })
    }
  }, [isAuthenticated, navigate])

  useEffect(() => {
    if (!captchaData) return
    const timeout = window.setTimeout(() => {
      form.resetFields(['captchaAnswer'])
      void refetchCaptcha()
    }, Math.max(0, Date.parse(captchaData.expiresAt) - Date.now()))
    return () => window.clearTimeout(timeout)
  }, [captchaData, refetchCaptcha, form])

  const handleFinish = async (values: LoginFormValue) => {
    if (isSubmitting || captcha.isFetching || captcha.isError || !captcha.data) return
    if (Date.parse(captcha.data.expiresAt) <= Date.now()) {
      refreshCaptcha()
      message.error('Mã xác nhận đã hết hạn. Vui lòng nhập mã mới.')
      return
    }
    setIsSubmitting(true)

    try {
      await login({ ...values, captchaId: captcha.data.captchaId })
      message.success('Đăng nhập thành công.')
      navigate(redirectTo, { replace: true })
    } catch (error) {
      message.error(errorMessage(error, 'Đăng nhập thất bại.'))
      // The server consumes a CAPTCHA on every attempt, including a wrong password.
      refreshCaptcha()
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
            form={form}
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

            <div className="login-captcha-challenge" aria-busy={captcha.isFetching}>
              {captcha.data && !captcha.isError && !captcha.isFetching
                ? <img src={captcha.data.imageDataUrl} alt="Ảnh mã xác nhận đăng nhập" width={224} height={72} />
                : <span role="status">{captcha.isError ? 'Chưa tải được mã xác nhận' : 'Đang tải mã xác nhận…'}</span>}
              <Button aria-label="Đổi mã xác nhận" icon={<ReloadOutlined />} onClick={refreshCaptcha} loading={captcha.isFetching} disabled={isSubmitting} />
            </div>
            {captcha.isError && <Alert className="login-captcha-error" type="error" showIcon title={errorMessage(captcha.error, 'Không thể tải mã xác nhận. Vui lòng thử lại.')} />}
            <Form.Item label="Mã xác nhận" name="captchaAnswer" extra="Nhập 6 ký tự trong ảnh, không phân biệt chữ hoa và chữ thường."
              rules={[{ required: true, message: 'Nhập mã xác nhận' }, { pattern: /^[a-zA-Z2-9]{6}$/, message: 'Mã xác nhận gồm 6 ký tự trong ảnh' }]}>
              <Input prefix={<SafetyOutlined />} placeholder="Nhập mã trong ảnh" autoComplete="off" autoCapitalize="characters" spellCheck={false} maxLength={6} size="large"
                disabled={isSubmitting || captcha.isFetching || captcha.isError || !captcha.data} />
            </Form.Item>

            <Button type="primary" htmlType="submit" block size="large" loading={isSubmitting} disabled={captcha.isFetching || captcha.isError || !captcha.data}>
              Đăng nhập
            </Button>
          </Form>
          {providers.data?.some(provider => provider.id === 'google' && provider.enabled) && <>
            <Divider>hoặc</Divider>
            <Button block size="large" icon={<GoogleOutlined />} loading={oauthPending} disabled={isSubmitting} onClick={() => {
              setOAuthPending(true)
              void beginGoogleOAuth('login', redirectTo).catch(error => {
                message.error(errorMessage(error, 'Không thể bắt đầu đăng nhập Google.'))
                setOAuthPending(false)
              })
            }}>Đăng nhập với Google</Button>
          </>}
          <p className="login-security"><LockOutlined /> Chỉ người dùng được cấp quyền mới có thể truy cập.</p>
        </div>
      </section>
    </main>
  )
}
