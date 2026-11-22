import * as signalR from '@microsoft/signalr'

import { apiConfig } from '../../api/apiConfig'
import type { NotificationItem } from '../../api/notificationApi'
import { tokenStorage } from '../../auth/tokenStorage'

export type NotificationHubHandlers = {
  onNotification: (notification: NotificationItem) => void
  onUnreadCount: (count: number) => void
  onReconnected: () => void
}

let connection: signalR.HubConnection | null = null

// Giữ một kết nối dùng chung để nhiều component không nhận lặp cùng thông báo.
export async function startNotificationHub(handlers: NotificationHubHandlers) {
  if (connection) return

  connection = new signalR.HubConnectionBuilder()
    .withUrl(`${apiConfig.notificationApiUrl}/hubs/notifications`, {
      accessTokenFactory: () => tokenStorage.getAccessToken() ?? '',
      transport: signalR.HttpTransportType.WebSockets,
      skipNegotiation: true,
    })
    .withAutomaticReconnect([0, 2_000, 5_000, 10_000, 30_000])
    .configureLogging(signalR.LogLevel.Warning)
    .build()

  connection.on('notification.received', handlers.onNotification)
  connection.on('notification.unread-count-changed', handlers.onUnreadCount)
  connection.onreconnected(handlers.onReconnected)

  try {
    await connection.start()
  } catch {
    await connection.stop()
    connection = null
  }
}

// Bỏ tham chiếu trước khi chờ đóng để phiên đăng nhập mới không tái sử dụng kết nối cũ.
export async function stopNotificationHub() {
  const active = connection
  connection = null
  if (active) await active.stop()
}
