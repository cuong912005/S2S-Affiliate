import { AuditOutlined, ReloadOutlined } from '@ant-design/icons'
import { useQuery } from '@tanstack/react-query'
import { Alert, Button, Card, Skeleton, Space, Typography } from 'antd'
import dayjs from 'dayjs'
import { useState } from 'react'

import { reportsApi } from '../../api/reportsApi'
import { useAuth } from '../../auth/useAuth'
import { MetricCard } from '../../shared/components/MetricCard'
import { QueryError } from '../../shared/components/QueryError'
import { ReportDateRange, type DateRange } from '../../shared/components/ReportDateRange'

export function AuditLogsPage() {
  const { currentUser } = useAuth()
  const [dateRange, setDateRange] = useState<DateRange>([dayjs().subtract(29, 'day'), dayjs()])
  const range = { fromDate: dateRange[0].format('YYYY-MM-DD'), toDate: dateRange[1].format('YYYY-MM-DD') }
  const summaryQuery = useQuery({ queryKey: ['audit-summary', currentUser?.userId, range], queryFn: () => reportsApi.getAdminAuditSummary(range) })
  const metric = summaryQuery.data

  return <>
    <div className="dashboard-toolbar">
      <div><h1 className="page-title">Nhật ký thao tác</h1><p className="page-subtitle">Theo dõi hoạt động hệ thống trong khoảng ngày đã chọn.</p></div>
      <Space wrap><ReportDateRange value={dateRange} onChange={setDateRange} /><Button icon={<ReloadOutlined />} loading={summaryQuery.isFetching} onClick={() => summaryQuery.refetch()}>Làm mới</Button></Space>
    </div>
    <Alert type="info" showIcon title="Lịch sử thao tác chi tiết chưa sẵn sàng" description="Hiện bạn có thể xem số liệu hoạt động tổng hợp. Lịch sử theo người thao tác và từng lần thay đổi sẽ hiển thị khi chức năng tra cứu được bổ sung." />
    {summaryQuery.isError && <QueryError onRetry={() => summaryQuery.refetch()} />}
    {summaryQuery.isLoading ? <Card className="report-section"><Skeleton active /></Card> : metric && <div className="metric-grid dashboard-metric-grid">
      <MetricCard title="Lượt nhấp trong kỳ" value={metric.clicks} icon={<AuditOutlined />} tone="blue" />
      <MetricCard title="Chuyển đổi trong kỳ" value={metric.conversions} icon={<AuditOutlined />} />
      <MetricCard title="Đánh dấu gian lận" value={metric.suspiciousCount} icon={<AuditOutlined />} tone="amber" />
    </div>}
    <Card title="Phạm vi số liệu" className="report-section"><Typography.Paragraph type="secondary" style={{ marginBottom: 0 }}>Các chỉ số trên phản ánh hoạt động lượt nhấp và chuyển đổi, không phải số lần người dùng chỉnh sửa dữ liệu.</Typography.Paragraph></Card>
  </>
}
