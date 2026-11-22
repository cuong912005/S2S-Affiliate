import { Alert, App, Button, Card, Space, Spin } from 'antd'
import { useEffect, useState } from 'react'
import { Link, useNavigate } from 'react-router-dom'
import { completeGoogleOAuth } from '../../auth/googleOAuth'
import { useAuth } from '../../auth/useAuth'
import { errorMessage } from '../../shared/utils/errors'

// Chỉ nhận phiên sau khi callback đã kiểm state và PKCE trong luồng OAuth dùng chung.
export function OAuthCallbackPage() {
  const { acceptOAuthSession } = useAuth()
  const { message } = App.useApp()
  const navigate = useNavigate()
  const [error, setError] = useState<string | null>(null)

  useEffect(() => {
    let active = true
    completeGoogleOAuth().then(async result => {
      if (!active) return
      if (result.session) await acceptOAuthSession(result.session)
      if (!active) return
      message.success(result.linked ? 'Đã liên kết tài khoản Google.' : 'Đăng nhập Google thành công.')
      navigate(result.linked ? '/profile' : result.returnTo, { replace: true })
    }).catch(cause => {
      if (active) setError(errorMessage(cause, 'Đăng nhập Google thất bại.'))
    })
    return () => { active = false }
  }, [acceptOAuthSession, message, navigate])

  return <main className="route-loading"><Card title="Đăng nhập Google">
    {error ? <Space orientation="vertical"><Alert type="error" showIcon title={error} /><Link to="/login"><Button>Quay lại đăng nhập</Button></Link></Space>
      : <Spin description="Đang xác minh tài khoản Google…" />}
  </Card></main>
}
