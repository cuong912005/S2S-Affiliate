// Dùng chung đường dẫn cho menu và điều hướng để đổi route không tạo liên kết nội bộ bị lệch.
export const appRoutes = {
  login: '/login',
  dashboard: '/',
  campaigns: '/campaigns',
  trackingLinks: '/tracking-links',
  conversions: '/conversions',
  publisherConversions: '/publisher-conversions',
  integrations: '/integrations',
  disputes: '/disputes',
  reconciliations: '/reconciliations',
  reports: '/reports',
  invoices: '/invoices',
  fraud: '/fraud',
  users: '/users',
  auditLogs: '/audit-logs',
  profile: '/profile',
  forbidden: '/403',
} as const
