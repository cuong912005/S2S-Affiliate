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
  AppstoreOutlined,
  TagsOutlined,
  TeamOutlined,
  MenuFoldOutlined,
  MenuUnfoldOutlined,
  LogoutOutlined,
  UserOutlined,
} from '@ant-design/icons'
import { Avatar, Button, Drawer, Dropdown, Grid, Layout, Menu, Space } from 'antd'
import { useState } from 'react'
import { Outlet, useLocation, useNavigate } from 'react-router-dom'

import { useAuth } from '../../auth/useAuth'
import { appRoutes } from '../../shared/constants/routes'
import { displayLabel, roleLabels } from '../../shared/constants/displayLabels'
import { NotificationBell } from '../../features/notifications/NotificationBell'

const { Header, Content, Sider } = Layout

const menuItems = [
  { key: appRoutes.dashboard, icon: <DashboardOutlined />, label: 'Tổng quan', permissions: [] },
  { key: appRoutes.campaigns, icon: <ShopOutlined />, label: 'Chiến dịch', permissions: ['campaigns.read'] },
  { key: appRoutes.products, icon: <AppstoreOutlined />, label: 'Danh mục sản phẩm', permissions: ['products.read'] },
  { key: appRoutes.conversionTypes, icon: <TagsOutlined />, label: 'Loại chuyển đổi', permissions: ['conversion-types.read'] },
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
    key: appRoutes.publisherConversions,
    icon: <SafetyCertificateOutlined />,
    label: 'Đơn & hoa hồng',
    permissions: ['publisher-conversions.read'],
  },
  {
    key: appRoutes.integrations,
    icon: <LinkOutlined />,
    label: 'Trung tâm tích hợp',
    permissions: ['integration-tests.run'],
  },
  {
    key: appRoutes.disputes,
    icon: <FileSearchOutlined />,
    label: 'Khiếu nại',
    permissions: ['disputes.read-own'],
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

// Lọc menu theo quyền của phiên để người dùng chỉ được dẫn tới chức năng có thể truy cập.
export function DashboardLayout() {
  const navigate = useNavigate()
  const location = useLocation()
  const { currentUser, hasAnyPermission, logout } = useAuth()
  const screens = Grid.useBreakpoint()
  const isDesktop = Boolean(screens.lg)
  const [collapsed, setCollapsed] = useState(false)
  const [mobileOpen, setMobileOpen] = useState(false)
  const visibleMenuItems = menuItems.filter((item) => hasAnyPermission(item.permissions))
  const selectedKey =
    visibleMenuItems.find((item) => location.pathname.startsWith(item.key) && item.key !== appRoutes.dashboard)?.key ??
    appRoutes.dashboard
  const initials = currentUser?.email.slice(0, 2).toUpperCase() ?? 'U'
  const currentPage = visibleMenuItems.find((item) => item.key === selectedKey)?.label ?? 'Tổng quan'

  const handleLogout = () => {
    logout()
    navigate(appRoutes.login)
  }

  const navigation = (
    <>
      <div className="app-logo">
        <span className="app-logo-mark">S2S</span>
        {(!collapsed || !isDesktop) && <div><strong>Affiliate</strong><span className="app-logo-caption">Tiếp thị liên kết</span></div>}
      </div>
      {(!collapsed || !isDesktop) && <div className="sidebar-section-label">KHÔNG GIAN LÀM VIỆC</div>}
      <Menu theme="dark" mode="inline" selectedKeys={[selectedKey]} items={visibleMenuItems.map(({ key, icon, label }) => ({ key, icon, label }))} onClick={({ key }) => { navigate(key); setMobileOpen(false) }} />
      {(!collapsed || !isDesktop) && <div className="sidebar-footer"><SafetyCertificateOutlined /><div><strong>Dữ liệu trong tầm tay</strong><span>Theo dõi hiệu quả mỗi ngày</span></div></div>}
    </>
  )

  return (
    <Layout className="app-shell">
      <a className="skip-link" href="#main-content">Đến nội dung chính</a>
      {isDesktop && <Sider width={244} collapsedWidth={80} collapsed={collapsed} className="app-sidebar">{navigation}</Sider>}
      <Drawer title="Điều hướng" placement="left" size={280} open={!isDesktop && mobileOpen} onClose={() => setMobileOpen(false)} className="navigation-drawer">{navigation}</Drawer>
      <Layout className="app-main">
        <Header className="app-header">
          <Space size={14} className="header-context">
            <Button type="text" aria-label={isDesktop ? (collapsed ? 'Mở rộng thanh điều hướng' : 'Thu gọn thanh điều hướng') : 'Mở menu điều hướng'} icon={isDesktop && !collapsed ? <MenuFoldOutlined /> : <MenuUnfoldOutlined />} onClick={() => isDesktop ? setCollapsed(!collapsed) : setMobileOpen(true)} />
            <div><span className="header-eyebrow">Không gian làm việc</span><strong className="header-page-name">{currentPage}</strong></div>
          </Space>
          <Space size={16}>
            <NotificationBell />
            <Dropdown trigger={['click']} menu={{ items: [
              { key: 'profile', icon: <UserOutlined />, label: 'Hồ sơ & cài đặt', onClick: () => navigate(appRoutes.profile) },
              { type: 'divider' },
              { key: 'logout', icon: <LogoutOutlined />, label: 'Đăng xuất', onClick: handleLogout },
            ] }}>
              <button className="account-button" aria-label="Mở menu tài khoản">
                <Avatar style={{ backgroundColor: '#d9f0e9', color: '#0f766e' }}>{initials}</Avatar>
                <span className="account-details"><strong>{currentUser?.email}</strong><span>{displayLabel(roleLabels, currentUser?.role)}</span></span>
              </button>
            </Dropdown>
          </Space>
        </Header>
        <Content className="app-content" id="main-content" tabIndex={-1}>
          <Outlet />
        </Content>
      </Layout>
    </Layout>
  )
}
