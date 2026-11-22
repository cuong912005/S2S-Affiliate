import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { App as AntdApp, ConfigProvider } from 'antd'
import viVN from 'antd/locale/vi_VN'
import dayjs from 'dayjs'
import 'dayjs/locale/vi'
import type { PropsWithChildren } from 'react'

import { AuthProvider } from '../auth/AuthContext'
import { NotificationProvider } from '../features/notifications/NotificationProvider'

dayjs.locale('vi')

const queryClient = new QueryClient({
  defaultOptions: {
    queries: {
      refetchOnWindowFocus: false,
      retry: 1,
      staleTime: 30_000,
    },
  },
})

// Đặt thông báo bên trong AuthProvider để kết nối realtime đi theo vòng đời phiên đăng nhập.
export function AppProviders({ children }: PropsWithChildren) {
  return (
    <ConfigProvider
      locale={viVN}
      form={{ validateMessages: { required: 'Vui lòng nhập ${label}.', types: { email: '${label} không hợp lệ.', url: '${label} không hợp lệ.' } } }}
      theme={{
        token: {
          borderRadius: 10,
          colorPrimary: '#0f766e',
          colorInfo: '#0f766e',
          colorSuccess: '#15803d',
          colorText: '#182b3a',
          colorTextSecondary: '#64748b',
          colorBorder: '#dce4eb',
          colorBgLayout: '#f3f6f8',
          controlHeight: 38,
          fontFamily:
            'Inter, ui-sans-serif, system-ui, -apple-system, BlinkMacSystemFont, "Segoe UI", sans-serif',
        },
        components: {
          Card: {
            borderRadiusLG: 14,
          },
          Table: { headerBg: '#f7f9fb', headerColor: '#536579', cellPaddingBlock: 14 },
          Menu: { itemHeight: 44, itemBorderRadius: 9, darkItemBg: '#102a35', darkItemSelectedBg: '#0f766e', darkItemColor: '#b8cbd3' },
          Statistic: { contentFontSize: 28, titleFontSize: 13 },
        },
      }}
    >
      <AntdApp>
        <QueryClientProvider client={queryClient}>
          <AuthProvider><NotificationProvider>{children}</NotificationProvider></AuthProvider>
        </QueryClientProvider>
      </AntdApp>
    </ConfigProvider>
  )
}
