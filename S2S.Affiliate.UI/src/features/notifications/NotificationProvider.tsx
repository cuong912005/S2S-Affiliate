import { useQueryClient } from '@tanstack/react-query'
import { App } from 'antd'
import { useEffect, type PropsWithChildren } from 'react'

import type { NotificationItem } from '../../api/notificationApi'
import { useAuth } from '../../auth/useAuth'
import { startNotificationHub, stopNotificationHub } from './notificationHub'

// Tải lại dữ liệu sau reconnect để bù các thông báo có thể bị bỏ lỡ trong lúc mất kết nối.
export function NotificationProvider({ children }: PropsWithChildren) {
  const { isAuthenticated } = useAuth()
  const queryClient = useQueryClient()
  const { notification } = App.useApp()

  useEffect(() => {
    if (!isAuthenticated) {
      void stopNotificationHub()
      queryClient.removeQueries({ queryKey: ['notifications'] })
      queryClient.removeQueries({ queryKey: ['notification-unread-count'] })
      return
    }

    const onNotification = (item: NotificationItem) => {
      queryClient.setQueryData<number>(['notification-unread-count'], (old = 0) => old + 1)
      void queryClient.invalidateQueries({ queryKey: ['notifications'] })
      notification.open({
        message: item.title,
        description: item.body,
        type: item.severity === 'critical' ? 'error' : item.severity === 'warning' ? 'warning' : 'info',
      })
    }
    void startNotificationHub({
      onNotification,
      onUnreadCount: (count) => queryClient.setQueryData(['notification-unread-count'], count),
      onReconnected: () => {
        void queryClient.invalidateQueries({ queryKey: ['notifications'] })
        void queryClient.invalidateQueries({ queryKey: ['notification-unread-count'] })
      },
    })

    return () => { void stopNotificationHub() }
  }, [isAuthenticated, notification, queryClient])

  return children
}
