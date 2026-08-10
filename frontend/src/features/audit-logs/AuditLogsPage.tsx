import { AuditOutlined, ReloadOutlined } from '@ant-design/icons'
import { useQuery } from '@tanstack/react-query'
import { Alert, Button, Card, DatePicker, Space, Statistic, Typography } from 'antd'
import dayjs, { type Dayjs } from 'dayjs'
import { useMemo, useState } from 'react'

import { reportsApi, type ReportRangeRequest } from '../../api/reportsApi'

function buildRange(dateRange: [Dayjs, Dayjs]): ReportRangeRequest {
  return {
    fromDate: dateRange[0].format('YYYY-MM-DD'),
    toDate: dateRange[1].format('YYYY-MM-DD'),
  }
}

export function AuditLogsPage() {
  const [dateRange, setDateRange] = useState<[Dayjs, Dayjs]>([dayjs().subtract(29, 'day'), dayjs()])
  const range = useMemo(() => buildRange(dateRange), [dateRange])

  const auditSummaryQuery = useQuery({
    queryKey: ['audit-summary', range.fromDate, range.toDate],
    queryFn: () => reportsApi.getAdminAuditSummary(range),
  })

  const metric = auditSummaryQuery.data

  return (
    <>
      <div className="dashboard-toolbar">
        <div>
          <h1 className="page-title">Nhật ký thao tác</h1>
          <p className="page-subtitle">Tổng hợp thao tác cập nhật dữ liệu. Tra cứu log chi tiết cần backend API bổ sung.</p>
        </div>
        <Space wrap>
          <DatePicker.RangePicker
            value={dateRange}
            allowClear={false}
            onChange={(value) => {
              if (value?.[0] && value[1]) {
                setDateRange([value[0], value[1]])
              }
            }}
          />
          <Button
            icon={<ReloadOutlined />}
            onClick={() => auditSummaryQuery.refetch()}
            loading={auditSummaryQuery.isFetching}
          >
            Tải lại
          </Button>
        </Space>
      </div>

      <Alert
        style={{ marginTop: 16 }}
        type="info"
        showIcon
        message="Backend hiện chưa có API tra cứu nhật ký thao tác chi tiết"
        description="Hệ thống đã ghi audit log trong Business Layer. Để hiển thị bảng lịch sử thao tác, cần bổ sung endpoint POST /api/v1/audit-logs/search và GET /api/v1/audit-logs/{id}."
      />

      <div className="metric-grid dashboard-metric-grid">
        <Card><Statistic title="Click liên quan" value={metric?.clicks ?? 0} loading={auditSummaryQuery.isLoading} /></Card>
        <Card><Statistic title="Chuyển đổi liên quan" value={metric?.conversions ?? 0} loading={auditSummaryQuery.isLoading} /></Card>
        <Card><Statistic title="Nghi vấn" value={metric?.suspiciousCount ?? 0} loading={auditSummaryQuery.isLoading} /></Card>
      </div>

      <Card title={<Space><AuditOutlined /> Hướng mở rộng API</Space>} style={{ marginTop: 16 }}>
        <Typography.Paragraph>
          Frontend đã có sẵn màn hình tổng hợp audit. Khi backend có API tra cứu chi tiết, có thể thêm bảng log với các cột:
          người thao tác, hành động, loại dữ liệu, mã dữ liệu, dữ liệu trước/sau, địa chỉ IP, trình duyệt và thời gian tạo.
        </Typography.Paragraph>
      </Card>
    </>
  )
}
