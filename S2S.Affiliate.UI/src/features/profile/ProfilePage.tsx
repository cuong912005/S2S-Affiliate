import { errorMessage } from '../../shared/utils/errors'
import { LockOutlined, SaveOutlined, SettingOutlined, UserOutlined } from '@ant-design/icons'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { App, Button, Card, Col, Form, Input, Row, Select, Space, Switch, Typography } from 'antd'
import { useEffect } from 'react'

import { profileApi, type UpdateUserProfileRequest, type UserSettings } from '../../api/profileApi'
import { useAuth } from '../../auth/useAuth'
import { NotificationRulesCard } from '../notifications/NotificationRulesCard'
import { QueryError } from '../../shared/components/QueryError'
import { GoogleAccountCard } from './GoogleAccountCard'

type PasswordForm = { currentPassword: string; newPassword: string; confirmPassword: string }

const timezoneOptions = [
  { value: 'Asia/Ho_Chi_Minh', label: 'Việt Nam (GMT+7)' },
  { value: 'Asia/Bangkok', label: 'Bangkok (GMT+7)' },
  { value: 'Asia/Singapore', label: 'Singapore (GMT+8)' },
  { value: 'UTC', label: 'UTC (GMT+0)' },
]

// Hồ sơ và cài đặt giữ phiên bản riêng để lưu một phần không ghi đè phần vừa đổi ở phiên khác.
export function ProfilePage() {
  const [profileForm] = Form.useForm<UpdateUserProfileRequest>()
  const [settingsForm] = Form.useForm<UserSettings>()
  const [passwordForm] = Form.useForm<PasswordForm>()
  const { message } = App.useApp()
  const { logout } = useAuth()
  const queryClient = useQueryClient()
  const profileQuery = useQuery({ queryKey: ['my-profile'], queryFn: profileApi.getProfile })
  const settingsQuery = useQuery({ queryKey: ['my-settings'], queryFn: profileApi.getSettings })

  const profileMutation = useMutation({
    mutationFn: profileApi.updateProfile,
    onSuccess: async () => { message.success('Đã cập nhật hồ sơ.'); await queryClient.invalidateQueries({ queryKey: ['my-profile'] }) },
    onError: (error) => message.error(errorMessage(error, 'Cập nhật hồ sơ thất bại.')),
  })
  const settingsMutation = useMutation({
    mutationFn: profileApi.updateSettings,
    onSuccess: async () => { message.success('Đã lưu cài đặt.'); await queryClient.invalidateQueries({ queryKey: ['my-settings'] }) },
    onError: (error) => message.error(errorMessage(error, 'Lưu cài đặt thất bại.')),
  })
  const passwordMutation = useMutation({
    mutationFn: ({ currentPassword, newPassword }: PasswordForm) => profileApi.changePassword(currentPassword, newPassword),
    onSuccess: () => { message.success('Đổi mật khẩu thành công. Vui lòng đăng nhập lại.'); passwordForm.resetFields(); logout() },
    onError: (error) => message.error(errorMessage(error, 'Đổi mật khẩu thất bại.')),
  })

  useEffect(() => {
    if (profileQuery.data) profileForm.setFieldsValue(profileQuery.data)
  }, [profileForm, profileQuery.data])

  useEffect(() => {
    if (settingsQuery.data) settingsForm.setFieldsValue(settingsQuery.data)
  }, [settingsForm, settingsQuery.data])

  return (
    <div>
      <div className="dashboard-toolbar">
        <div><h1 className="page-title">Hồ sơ & cài đặt</h1><p className="page-subtitle">Quản lý thông tin cá nhân, tùy chọn trải nghiệm và bảo mật tài khoản.</p></div>
      </div>
      {(profileQuery.isError || settingsQuery.isError) && <QueryError onRetry={() => { void profileQuery.refetch(); void settingsQuery.refetch() }} />}
      <Row gutter={[16, 16]} style={{ marginTop: 16 }}>
        <Col xs={24} lg={12}>
          <Card title={<Space><UserOutlined />Hồ sơ cá nhân</Space>} loading={profileQuery.isLoading}>
            <Form form={profileForm} layout="vertical" onFinish={(values) => profileMutation.mutate(values)}>
              <Form.Item name="rowVersion" hidden><Input /></Form.Item>
              <Form.Item label="Email"><Input value={profileQuery.data?.email} disabled /></Form.Item>
              <Form.Item label="Tên hiển thị" name="displayName"><Input maxLength={200} /></Form.Item>
              <Form.Item label="Số điện thoại" name="phoneNumber"><Input maxLength={30} /></Form.Item>
              <Form.Item label="Công ty / tổ chức" name="companyName"><Input maxLength={200} /></Form.Item>
              <Button type="primary" htmlType="submit" icon={<SaveOutlined />} loading={profileMutation.isPending}>Lưu hồ sơ</Button>
            </Form>
          </Card>
        </Col>
        <Col xs={24} lg={12}>
          <Card title={<Space><SettingOutlined />Tùy chọn</Space>} loading={settingsQuery.isLoading}>
            <Form form={settingsForm} layout="vertical" onFinish={(values) => settingsMutation.mutate(values)}>
              <Form.Item name="rowVersion" hidden><Input /></Form.Item>
              <Form.Item label="Ngôn ngữ" name="locale" rules={[{ required: true }]}><Select options={[{ value: 'vi-VN', label: 'Tiếng Việt' }, { value: 'en-US', label: 'Tiếng Anh' }]} /></Form.Item>
              <Form.Item label="Múi giờ" name="timezone" rules={[{ required: true }]}><Select options={timezoneOptions} /></Form.Item>
              <Form.Item label="Nhận thông báo qua email" name="emailNotificationsEnabled" valuePropName="checked"><Switch /></Form.Item>
              <Form.Item label="Nhận báo cáo tuần" name="weeklyReportEnabled" valuePropName="checked"><Switch /></Form.Item>
              <Form.Item label="Nhận tin tức sản phẩm" name="productUpdatesEnabled" valuePropName="checked"><Switch /></Form.Item>
              <Button type="primary" htmlType="submit" icon={<SaveOutlined />} loading={settingsMutation.isPending}>Lưu cài đặt</Button>
            </Form>
          </Card>
        </Col>
        <Col xs={24} lg={12}>
          <Card title={<Space><LockOutlined />Bảo mật</Space>}>
            <Typography.Paragraph type="secondary">Đổi mật khẩu sẽ đăng xuất mọi phiên đang hoạt động để bảo vệ tài khoản.</Typography.Paragraph>
            <Form form={passwordForm} layout="vertical" onFinish={(values) => passwordMutation.mutate(values)}>
              <Form.Item label="Mật khẩu hiện tại" name="currentPassword" rules={[{ required: true, message: 'Nhập mật khẩu hiện tại' }]}><Input.Password /></Form.Item>
              <Form.Item label="Mật khẩu mới" name="newPassword" rules={[{ required: true, min: 8, message: 'Mật khẩu mới tối thiểu 8 ký tự' }]}><Input.Password /></Form.Item>
              <Form.Item label="Xác nhận mật khẩu mới" name="confirmPassword" dependencies={['newPassword']} rules={[{ required: true, message: 'Xác nhận mật khẩu mới' }, ({ getFieldValue }) => ({ validator: (_, value) => !value || getFieldValue('newPassword') === value ? Promise.resolve() : Promise.reject(new Error('Mật khẩu xác nhận chưa khớp')) })]}><Input.Password /></Form.Item>
              <Button danger htmlType="submit" icon={<LockOutlined />} loading={passwordMutation.isPending}>Đổi mật khẩu</Button>
            </Form>
          </Card>
        </Col>
        <Col xs={24}>
          <GoogleAccountCard />
        </Col>
        <Col xs={24}>
          <NotificationRulesCard />
        </Col>
      </Row>
    </div>
  )
}
