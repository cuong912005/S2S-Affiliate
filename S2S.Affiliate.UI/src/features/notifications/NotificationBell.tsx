import { BellOutlined, CheckOutlined } from '@ant-design/icons'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { App, Badge, Button, Divider, Drawer, Empty, List, Popover, Space, Tag, Typography } from 'antd'
import dayjs from 'dayjs'
import { useState } from 'react'
import { useNavigate } from 'react-router-dom'

import { notificationApi, type NotificationItem } from '../../api/notificationApi'
import { displayLabel, severityLabels } from '../../shared/constants/displayLabels'
import { errorMessage } from '../../shared/utils/errors'
import { QueryError } from '../../shared/components/QueryError'

const severityColor = { info: 'blue', warning: 'orange', critical: 'red' } as const

// Ghi nhận đã đọc khi mở thông báo để số chưa đọc đồng bộ với hành động điều hướng.
export function NotificationBell() {
  const { message } = App.useApp()
  const [drawerOpen, setDrawerOpen] = useState(false)
  const navigate = useNavigate()
  const queryClient = useQueryClient()
  const unreadQuery = useQuery({ queryKey: ['notification-unread-count'], queryFn: notificationApi.getUnreadCount })
  const listQuery = useQuery({
    queryKey: ['notifications', drawerOpen ? 50 : 8],
    queryFn: () => notificationApi.getNotifications({ limit: drawerOpen ? 50 : 8 }),
  })
  const markRead = useMutation({
    mutationFn: notificationApi.markRead,
    onSuccess: () => refresh(),
    onError: (error) => message.error(errorMessage(error, 'Không thể đánh dấu đã đọc.')),
  })
  const markAll = useMutation({
    mutationFn: notificationApi.markAllRead,
    onSuccess: () => refresh(),
    onError: (error) => message.error(errorMessage(error, 'Không thể đánh dấu đã đọc.')),
  })

  const refresh = () => {
    void queryClient.invalidateQueries({ queryKey: ['notifications'] })
    void queryClient.invalidateQueries({ queryKey: ['notification-unread-count'] })
  }

  const openItem = (item: NotificationItem) => {
    if (!item.readAt) markRead.mutate(item.id)
    if (item.actionUrl) navigate(item.actionUrl)
  }

  const content = (
    <div style={{ width: 380, maxWidth: '80vw' }}>
      <Space style={{ width: '100%', justifyContent: 'space-between' }}>
        <Typography.Text strong>Thông báo</Typography.Text>
        <Button type="link" size="small" onClick={() => markAll.mutate()} loading={markAll.isPending}>Đọc tất cả</Button>
      </Space>
      <Divider style={{ margin: '8px 0' }} />
      {listQuery.isError && <QueryError onRetry={() => listQuery.refetch()} />}
      <NotificationList items={listQuery.data?.items ?? []} loading={listQuery.isLoading} onOpen={openItem} />
      <Button type="link" block onClick={() => setDrawerOpen(true)}>Xem tất cả</Button>
    </div>
  )

  return (
    <>
      <Popover content={content} trigger="click" placement="bottomRight">
        <Badge count={unreadQuery.data ?? 0} overflowCount={99}>
          <Button aria-label="Thông báo" shape="circle" icon={<BellOutlined />} />
        </Badge>
      </Popover>
      <Drawer
        title="Tất cả thông báo"
        size="large"
        open={drawerOpen}
        onClose={() => setDrawerOpen(false)}
        extra={<Button icon={<CheckOutlined />} onClick={() => markAll.mutate()}>Đọc tất cả</Button>}
      >
        {listQuery.isError && <QueryError onRetry={() => listQuery.refetch()} />}
        <NotificationList items={listQuery.data?.items ?? []} loading={listQuery.isLoading} onOpen={openItem} />
      </Drawer>
    </>
  )
}

function NotificationList({ items, loading, onOpen }: {
  items: NotificationItem[]
  loading: boolean
  onOpen: (item: NotificationItem) => void
}) {
  return (
    <List
      loading={loading}
      locale={{ emptyText: <Empty image={Empty.PRESENTED_IMAGE_SIMPLE} description="Chưa có thông báo" /> }}
      dataSource={items}
      renderItem={(item) => (
        <List.Item onClick={() => onOpen(item)} style={{ cursor: 'pointer', opacity: item.readAt ? 0.66 : 1 }}>
          <List.Item.Meta
            title={<Space wrap><span>{item.title}</span><Tag color={severityColor[item.severity]}>{displayLabel(severityLabels, item.severity)}</Tag></Space>}
            description={<><div>{item.body}</div><Typography.Text type="secondary">{dayjs(item.createdAt).format('DD/MM/YYYY HH:mm')}</Typography.Text></>}
          />
        </List.Item>
      )}
    />
  )
}
