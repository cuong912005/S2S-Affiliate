import { createBrowserRouter, Navigate } from 'react-router-dom'

import { RequireAuth } from '../auth/RequireAuth'
import { RequirePermission } from '../auth/RequirePermission'
import { DashboardLayout } from './layout/DashboardLayout'
import { appRoutes } from '../shared/constants/routes'
import { OAuthCallbackPage } from '../features/auth/OAuthCallbackPage'
import { ProductsPage, ConversionTypesPage } from './pages'

import { CampaignsPage, ConversionsPage, DashboardHomePage, InvoicesPage, LoginPage, ReconciliationsPage, ReportsPage, AuditLogsPage, FraudPage, ForbiddenPage, TrackingLinksPage, UsersPage, ProfilePage, PublisherConversionsPage, IntegrationCenterPage, DisputesPage, PageLoading } from './pages'

// Ghép kiểm đăng nhập và kiểm quyền ở route để truy cập URL trực tiếp vẫn được kiểm soát.
export const router = createBrowserRouter([
  { path: '/oauth/callback', element: <OAuthCallbackPage /> },
  {
    path: appRoutes.login,
    element: <PageLoading><LoginPage /></PageLoading>,
  },
  {
    path: appRoutes.forbidden,
    element: <PageLoading><ForbiddenPage /></PageLoading>,
  },
  {
    path: appRoutes.dashboard,
    element: (
      <RequireAuth>
        <DashboardLayout />
      </RequireAuth>
    ),
    children: [
      {
        path: 'products',
        element: <RequirePermission permissions={['products.read']}><PageLoading><ProductsPage /></PageLoading></RequirePermission>,
      },
      {
        path: 'conversion-types',
        element: <RequirePermission permissions={['conversion-types.read']}><PageLoading><ConversionTypesPage /></PageLoading></RequirePermission>,
      },
      {
        index: true,
        element: <PageLoading><DashboardHomePage /></PageLoading>,
      },
      {
        path: 'campaigns',
        element: (
          <RequirePermission permissions={['campaigns.read']}>
            <PageLoading><CampaignsPage /></PageLoading>
          </RequirePermission>
        ),
      },
      {
        path: 'tracking-links',
        element: (
          <RequirePermission permissions={['tracking-links.read']}>
            <PageLoading><TrackingLinksPage /></PageLoading>
          </RequirePermission>
        ),
      },
      {
        path: 'conversions',
        element: (
          <RequirePermission permissions={['conversions.read']}>
            <PageLoading><ConversionsPage /></PageLoading>
          </RequirePermission>
        ),
      },
      {
        path: 'publisher-conversions',
        element: (
          <RequirePermission permissions={['publisher-conversions.read']}>
            <PageLoading><PublisherConversionsPage /></PageLoading>
          </RequirePermission>
        ),
      },
      {
        path: 'integrations',
        element: (
          <RequirePermission permissions={['integration-tests.run']}>
            <PageLoading><IntegrationCenterPage /></PageLoading>
          </RequirePermission>
        ),
      },
      {
        path: 'disputes',
        element: (
          <RequirePermission permissions={['disputes.read-own']}>
            <PageLoading><DisputesPage /></PageLoading>
          </RequirePermission>
        ),
      },
      {
        path: 'reconciliations',
        element: (
          <RequirePermission permissions={['reconciliations.read']}>
            <PageLoading><ReconciliationsPage /></PageLoading>
          </RequirePermission>
        ),
      },
      {
        path: 'reports',
        element: (
          <RequirePermission permissions={['reports.admin', 'reports.advertiser', 'reports.publisher']}>
            <PageLoading><ReportsPage /></PageLoading>
          </RequirePermission>
        ),
      },
      {
        path: 'invoices',
        element: (
          <RequirePermission permissions={['invoices.read']}>
            <PageLoading><InvoicesPage /></PageLoading>
          </RequirePermission>
        ),
      },
      {
        path: 'fraud',
        element: (
          <RequirePermission permissions={['fraud-rules.read', 'fraud-rules.test']}>
            <PageLoading><FraudPage /></PageLoading>
          </RequirePermission>
        ),
      },
      {
        path: 'users',
        element: (
          <RequirePermission permissions={['users.read']}>
            <PageLoading><UsersPage /></PageLoading>
          </RequirePermission>
        ),
      },
      {
        path: 'profile',
        element: <PageLoading><ProfilePage /></PageLoading>,
      },
      {
        path: 'audit-logs',
        element: (
          <RequirePermission permissions={['audit-logs.read']}>
            <PageLoading><AuditLogsPage /></PageLoading>
          </RequirePermission>
        ),
      },
    ],
  },
  {
    path: '*',
    element: <Navigate to={appRoutes.dashboard} replace />,
  },
])
