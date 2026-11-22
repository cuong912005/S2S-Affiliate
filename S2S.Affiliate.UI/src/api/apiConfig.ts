// Tách origin từng API để cùng giao diện chạy được với gateway hoặc các dịch vụ cục bộ.
export const apiConfig = {
  managementApiUrl: import.meta.env.VITE_MANAGEMENT_API_URL ?? 'http://localhost:8083',
  dashboardApiUrl: import.meta.env.VITE_DASHBOARD_API_URL ?? 'http://localhost:8084',
  trackingApiUrl: import.meta.env.VITE_TRACKING_API_URL ?? 'http://localhost:8081',
  postbackApiUrl: import.meta.env.VITE_POSTBACK_API_URL ?? 'http://localhost:8082',
  fraudApiUrl: import.meta.env.VITE_FRAUD_API_URL ?? 'http://localhost:8088',
  notificationApiUrl: import.meta.env.VITE_NOTIFICATION_API_URL ?? 'http://localhost:8089',
} as const
