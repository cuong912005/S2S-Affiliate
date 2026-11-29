import { lazy, Suspense } from 'react'
import { Spin } from 'antd'

// Tải trang theo nhu cầu để màn hình đăng nhập không phải tải trước toàn bộ tính năng.
export const CampaignsPage = lazy(() => import('../features/campaigns/CampaignsPage').then((module) => ({ default: module.CampaignsPage })))
export const ProductsPage = lazy(() => import('../features/dictionaries/ProductsPage').then((module) => ({ default: module.ProductsPage })))
export const ConversionTypesPage = lazy(() => import('../features/dictionaries/ConversionTypesPage').then((module) => ({ default: module.ConversionTypesPage })))
export const ConversionsPage = lazy(() => import('../features/conversions/ConversionsPage').then((module) => ({ default: module.ConversionsPage })))
export const DashboardHomePage = lazy(() => import('../features/dashboard/DashboardHomePage').then((module) => ({ default: module.DashboardHomePage })))
export const InvoicesPage = lazy(() => import('../features/invoices/InvoicesPage').then((module) => ({ default: module.InvoicesPage })))
export const LoginPage = lazy(() => import('../features/auth/LoginPage').then((module) => ({ default: module.LoginPage })))
export const ReconciliationsPage = lazy(() => import('../features/reconciliations/ReconciliationsPage').then((module) => ({ default: module.ReconciliationsPage })))
export const ReportsPage = lazy(() => import('../features/reports/ReportsPage').then((module) => ({ default: module.ReportsPage })))
export const AuditLogsPage = lazy(() => import('../features/audit-logs/AuditLogsPage').then((module) => ({ default: module.AuditLogsPage })))
export const FraudPage = lazy(() => import('../features/fraud/FraudPage').then((module) => ({ default: module.FraudPage })))
export const ForbiddenPage = lazy(() => import('../features/system/ForbiddenPage').then((module) => ({ default: module.ForbiddenPage })))
export const TrackingLinksPage = lazy(() => import('../features/tracking-links/TrackingLinksPage').then((module) => ({ default: module.TrackingLinksPage })))
export const UsersPage = lazy(() => import('../features/users/UsersPage').then((module) => ({ default: module.UsersPage })))
export const ProfilePage = lazy(() => import('../features/profile/ProfilePage').then((module) => ({ default: module.ProfilePage })))
export const PublisherConversionsPage = lazy(() => import('../features/publisher-conversions/PublisherConversionsPage').then((module) => ({ default: module.PublisherConversionsPage })))
export const IntegrationCenterPage = lazy(() => import('../features/integrations/IntegrationCenterPage').then((module) => ({ default: module.IntegrationCenterPage })))
export const DisputesPage = lazy(() => import('../features/disputes/DisputesPage').then((module) => ({ default: module.DisputesPage })))

export function PageLoading({ children }: { children: React.ReactNode }) {
  return <Suspense fallback={<div className="route-loading"><Spin description="Đang tải giao diện…" /></div>}>{children}</Suspense>
}
