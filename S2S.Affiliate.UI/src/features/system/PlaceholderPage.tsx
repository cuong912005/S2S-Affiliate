import { ToolOutlined } from '@ant-design/icons'
import { Card, Empty, Typography } from 'antd'

type PlaceholderPageProps = {
  title: string
  description: string
}

// Hiển thị trạng thái trống rõ ràng để chức năng chưa có dữ liệu không bị hiểu là lỗi tải trang.
export function PlaceholderPage({ title, description }: PlaceholderPageProps) {
  return (
    <Card>
      <Typography.Title level={3}>{title}</Typography.Title>
      <Empty image={<ToolOutlined style={{ color: '#2563eb', fontSize: 48 }} />} description={description} />
    </Card>
  )
}
