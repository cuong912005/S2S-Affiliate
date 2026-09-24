import { createBrowserRouter, Navigate } from 'react-router-dom'

import { RequireAuth } from '../auth/RequireAuth'
import { RequirePermission } from '../auth/RequirePermission'
import { DashboardLayout } from './layout/DashboardLayout'
import { CampaignsPage } from '../features/campaigns/CampaignsPage'
import { ConversionsPage } from '../features/conversions/ConversionsPage'
import { DashboardHomePage } from '../features/dashboard/DashboardHomePage'
import { InvoicesPage } from '../features/invoices/InvoicesPage'
import { LoginPage } from '../features/auth/LoginPage'
import { ReconciliationsPage } from '../features/reconciliations/ReconciliationsPage'
import { ReportsPage } from '../features/reports/ReportsPage'
import { AuditLogsPage } from '../features/audit-logs/AuditLogsPage'
import { FraudPage } from '../features/fraud/FraudPage'
import { ForbiddenPage } from '../features/system/ForbiddenPage'
import { TrackingLinksPage } from '../features/tracking-links/TrackingLinksPage'
import { UsersPage } from '../features/users/UsersPage'
import { ProfilePage } from '../features/profile/ProfilePage'
import { appRoutes } from '../shared/constants/routes'

export const router = createBrowserRouter([
  {
    path: appRoutes.login,
    element: <LoginPage />,
  },
  {
    path: appRoutes.forbidden,
    element: <ForbiddenPage />,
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
        index: true,
        element: <DashboardHomePage />,
      },
      {
        path: 'campaigns',
        element: (
          <RequirePermission permissions={['campaigns.read']}>
            <CampaignsPage />
          </RequirePermission>
        ),
      },
      {
        path: 'tracking-links',
        element: (
          <RequirePermission permissions={['tracking-links.read']}>
            <TrackingLinksPage />
          </RequirePermission>
        ),
      },
      {
        path: 'conversions',
        element: (
          <RequirePermission permissions={['conversions.read']}>
            <ConversionsPage />
          </RequirePermission>
        ),
      },
      {
        path: 'reconciliations',
        element: (
          <RequirePermission permissions={['reconciliations.read']}>
            <ReconciliationsPage />
          </RequirePermission>
        ),
      },
      {
        path: 'reports',
        element: (
          <RequirePermission permissions={['reports.admin', 'reports.advertiser', 'reports.publisher']}>
            <ReportsPage />
          </RequirePermission>
        ),
      },
      {
        path: 'invoices',
        element: (
          <RequirePermission permissions={['invoices.read']}>
            <InvoicesPage />
          </RequirePermission>
        ),
      },
      {
        path: 'fraud',
        element: (
          <RequirePermission permissions={['fraud-rules.read', 'fraud-rules.test']}>
            <FraudPage />
          </RequirePermission>
        ),
      },
      {
        path: 'users',
        element: (
          <RequirePermission permissions={['users.read']}>
            <UsersPage />
          </RequirePermission>
        ),
      },
      {
        path: 'profile',
        element: <ProfilePage />,
      },
      {
        path: 'audit-logs',
        element: (
          <RequirePermission permissions={['audit-logs.read']}>
            <AuditLogsPage />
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
