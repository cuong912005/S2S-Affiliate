import { GoogleOutlined } from '@ant-design/icons'
import { useMutation, useQuery } from '@tanstack/react-query'
import { Alert, App, Button, Card, Form, Input, Space, Typography } from 'antd'
import { authApi } from '../../api/authApi'
import { beginGoogleOAuth } from '../../auth/googleOAuth'
import { useAuth } from '../../auth/useAuth'
import { errorMessage } from '../../shared/utils/errors'
import { QueryError } from '../../shared/components/QueryError'

// Liên kết và gỡ Google cần xác minh mật khẩu để bảo vệ cách đăng nhập của tài khoản hiện tại.
export function GoogleAccountCard() {
  const { message } = App.useApp()
  const { logout } = useAuth()
  const providers = useQuery({ queryKey: ['oauth-providers'], queryFn: authApi.oauthProviders, retry: false })
  const identities = useQuery({ queryKey: ['external-identities'], queryFn: authApi.externalIdentities })
  const google = identities.data?.find(identity => identity.provider === 'google')
  const mutation = useMutation({
    mutationFn: async ({ currentPassword }: { currentPassword: string }) => {
      if (google) {
        await authApi.unlinkGoogle(currentPassword)
        logout()
      } else await beginGoogleOAuth('link', '/profile', currentPassword)
    },
    onSuccess: () => { if (google) message.success('Đã hủy liên kết Google. Vui lòng đăng nhập lại.') },
    onError: error => message.error(errorMessage(error, 'Không thể cập nhật liên kết Google.')),
  })

  return <Card title={<Space><GoogleOutlined />Tài khoản Google</Space>} loading={providers.isLoading || identities.isLoading}>
    {providers.isError || identities.isError ? <QueryError onRetry={() => { void providers.refetch(); void identities.refetch() }} /> : <>
      <Typography.Paragraph>{google ? `Đã liên kết: ${google.email}` : 'Liên kết Google để đăng nhập bằng tài khoản đã được cấp quyền trong hệ thống.'}</Typography.Paragraph>
      {!providers.data?.some(provider => provider.enabled) && !google
        ? <Alert type="info" showIcon title="Đăng nhập Google chưa được cấu hình." />
        : <Form layout="vertical" onFinish={values => mutation.mutate(values)}>
          <Form.Item label="Xác nhận mật khẩu hiện tại" name="currentPassword" rules={[{ required: true, message: 'Nhập mật khẩu hiện tại' }]}>
            <Input.Password autoComplete="current-password" />
          </Form.Item>
          <Button htmlType="submit" danger={!!google} icon={<GoogleOutlined />} loading={mutation.isPending}>
            {google ? 'Hủy liên kết Google' : 'Liên kết tài khoản Google'}
          </Button>
        </Form>}
    </>}
  </Card>
}
