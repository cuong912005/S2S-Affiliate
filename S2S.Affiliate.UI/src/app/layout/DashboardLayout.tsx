import {
  AuditOutlined,
  BarChartOutlined,
  DashboardOutlined,
  DollarOutlined,
  FileSearchOutlined,
  LinkOutlined,
  SecurityScanOutlined,
  SettingOutlined,
  SafetyCertificateOutlined,
  ShopOutlined,
  TeamOutlined,
} from '@ant-design/icons'
import { Avatar, Button, Layout, Menu, Space, Tag, Typography } from 'antd'
import { Outlet, useLocation, useNavigate } from 'react-router-dom'

import { useAuth } from '../../auth/useAuth'
import { appRoutes } from '../../shared/constants/routes'
import { displayLabel, roleLabels } from '../../shared/constants/displayLabels'
import { NotificationBell } from '../../features/notifications/NotificationBell'

const { Header, Content, Sider } = Layout

const menuItems = [
  { key: appRoutes.dashboard, icon: <DashboardOutlined />, label: 'Tổng quan', permissions: [] },
  { key: appRoutes.campaigns, icon: <ShopOutlined />, label: 'Chiến dịch', permissions: ['campaigns.read'] },
  {
    key: appRoutes.trackingLinks,
    icon: <LinkOutlined />,
    label: 'Liên kết theo dõi',
    permissions: ['tracking-links.read'],
  },
  {
    key: appRoutes.conversions,
    icon: <SafetyCertificateOutlined />,
    label: 'Chuyển đổi',
    permissions: ['conversions.read'],
  },
  {
    key: appRoutes.reconciliations,
    icon: <FileSearchOutlined />,
    label: 'Đối soát',
    permissions: ['reconciliations.read'],
  },
  {
    key: appRoutes.reports,
    icon: <BarChartOutlined />,
    label: 'Báo cáo',
    permissions: ['reports.admin', 'reports.advertiser', 'reports.publisher'],
  },
  { key: appRoutes.invoices, icon: <DollarOutlined />, label: 'Hóa đơn', permissions: ['invoices.read'] },
  {
    key: appRoutes.fraud,
    icon: <SecurityScanOutlined />,
    label: 'Gian lận',
    permissions: ['fraud-rules.read', 'fraud-rules.test'],
  },
  { key: appRoutes.users, icon: <TeamOutlined />, label: 'Người dùng', permissions: ['users.read'] },
  { key: appRoutes.auditLogs, icon: <AuditOutlined />, label: 'Nhật ký thao tác', permissions: ['audit-logs.read'] },
  { key: appRoutes.profile, icon: <SettingOutlined />, label: 'Hồ sơ & cài đặt', permissions: [] },
]

export function DashboardLayout() {
  const navigate = useNavigate()
  const location = useLocation()
  const { currentUser, hasAnyPermission, logout } = useAuth()
  const visibleMenuItems = menuItems.filter((item) => hasAnyPermission(item.permissions))
  const selectedKey =
    visibleMenuItems.find((item) => location.pathname.startsWith(item.key) && item.key !== appRoutes.dashboard)?.key ??
    appRoutes.dashboard
  const initials = currentUser?.email.slice(0, 2).toUpperCase() ?? 'U'

  const handleLogout = () => {
    logout()
    navigate(appRoutes.login)
  }

  return (
    <Layout className="app-shell">
      <Sider width={248} breakpoint="lg" collapsedWidth="0" className="app-sidebar">
        <div className="app-logo">
          <span className="app-logo-mark">S2S</span>
          <span>Affiliate</span>
        </div>
        <Menu
          theme="dark"
          mode="inline"
          selectedKeys={[selectedKey]}
          items={visibleMenuItems}
          onClick={({ key }) => navigate(key)}
        />
      </Sider>
      <Layout>
        <Header className="app-header">
          <div>
            <Typography.Text strong>Bảng điều khiển quản trị</Typography.Text>
            <div className="muted-text">{currentUser?.email}</div>
          </div>
          <Space>
            <NotificationBell />
            <Tag color="blue">{displayLabel(roleLabels, currentUser?.role)}</Tag>
            <Avatar style={{ backgroundColor: '#2563eb' }}>{initials}</Avatar>
            <Button onClick={handleLogout}>Đăng xuất</Button>
          </Space>
        </Header>
        <Content className="app-content">
          <Outlet />
        </Content>
      </Layout>
    </Layout>
  )
}
