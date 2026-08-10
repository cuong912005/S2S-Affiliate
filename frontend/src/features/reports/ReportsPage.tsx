import { DownloadOutlined, ReloadOutlined } from '@ant-design/icons'
import { useMutation, useQuery } from '@tanstack/react-query'
import { App, Button, Card, DatePicker, Select, Space, Statistic, Table, Tag, Typography } from 'antd'
import type { ColumnsType } from 'antd/es/table'
import dayjs, { type Dayjs } from 'dayjs'
import { useMemo, useState } from 'react'

import {
  reportsApi,
  type ExportTaskView,
  type ReportBreakdownView,
  type ReportMetricView,
  type ReportRangeRequest,
} from '../../api/reportsApi'
import { useAuth } from '../../auth/useAuth'
import { displayLabel, taskStatusLabels } from '../../shared/constants/displayLabels'

type ReportMode = {
  label: string
  value: string
  type: 'metric' | 'breakdown'
  load: (range: ReportRangeRequest) => Promise<ReportMetricView | ReportBreakdownView[]>
}

const moneyFormatter = new Intl.NumberFormat('vi-VN', {
  maximumFractionDigits: 0,
})

const taskStatusColor: Record<ExportTaskView['status'], string> = {
  Pending: 'orange',
  Running: 'blue',
  Completed: 'green',
  Failed: 'red',
  Cancelled: 'default',
}

function buildRange(dateRange: [Dayjs, Dayjs]): ReportRangeRequest {
  return {
    fromDate: dateRange[0].format('YYYY-MM-DD'),
    toDate: dateRange[1].format('YYYY-MM-DD'),
  }
}

function getReportModes(role: string | undefined): ReportMode[] {
  if (role === 'Admin') {
    return [
      { label: 'Tổng quan quản trị viên', value: 'admin:overview', type: 'metric', load: reportsApi.getAdminOverview },
      { label: 'Gian lận', value: 'admin:fraud', type: 'metric', load: reportsApi.getAdminFraud },
      { label: 'Doanh thu', value: 'admin:revenue', type: 'metric', load: reportsApi.getAdminRevenue },
      { label: 'Tổng hợp nhật ký thao tác', value: 'admin:audit-summary', type: 'metric', load: reportsApi.getAdminAuditSummary },
    ]
  }

  if (role === 'Advertiser') {
    return [
      {
        label: 'Hiệu quả chiến dịch',
        value: 'advertiser:campaign-performance',
        type: 'breakdown',
        load: reportsApi.getAdvertiserCampaignPerformance,
      },
      {
        label: 'Chuyển đổi của nhà quảng cáo',
        value: 'advertiser:conversions',
        type: 'metric',
        load: reportsApi.getAdvertiserConversions,
      },
      {
        label: 'Đối soát của nhà quảng cáo',
        value: 'advertiser:reconciliation',
        type: 'metric',
        load: reportsApi.getAdvertiserReconciliation,
      },
    ]
  }

  return [
    { label: 'Hiệu quả nhà phân phối', value: 'publisher:performance', type: 'metric', load: reportsApi.getPublisherPerformance },
    { label: 'Thu nhập nhà phân phối', value: 'publisher:earnings', type: 'metric', load: reportsApi.getPublisherEarnings },
  ]
}

function isMetric(data: ReportMetricView | ReportBreakdownView[] | undefined): data is ReportMetricView {
  return Boolean(data && !Array.isArray(data))
}

export function ReportsPage() {
  const { message } = App.useApp()
  const { currentUser } = useAuth()
  const reportModes = useMemo(() => getReportModes(currentUser?.role), [currentUser?.role])
  const [dateRange, setDateRange] = useState<[Dayjs, Dayjs]>([dayjs().subtract(29, 'day'), dayjs()])
  const [reportType, setReportType] = useState(reportModes[0]?.value)
  const [format, setFormat] = useState('xlsx')
  const [exportTask, setExportTask] = useState<ExportTaskView | null>(null)
  const range = useMemo(() => buildRange(dateRange), [dateRange])
  const currentMode = reportModes.find((mode) => mode.value === reportType) ?? reportModes[0]

  const reportQuery = useQuery({
    queryKey: ['report-page', currentUser?.role, reportType, range.fromDate, range.toDate],
    queryFn: () => currentMode.load(range),
    enabled: Boolean(currentMode),
  })

  const taskQuery = useQuery({
    queryKey: ['export-task', exportTask?.taskId],
    queryFn: () => reportsApi.getExportTask(exportTask?.taskId ?? ''),
    enabled: Boolean(exportTask?.taskId),
    refetchInterval: (query) => {
      const status = query.state.data?.status
      return status === 'Pending' || status === 'Running' ? 3000 : false
    },
  })

  const exportMutation = useMutation({
    mutationFn: () => reportsApi.exportReport({ reportType: currentMode.value, range, format }),
    onSuccess: (task) => {
      setExportTask(task)
      message.success('Đã tạo tác vụ xuất báo cáo.')
    },
    onError: (error) => message.error(error instanceof Error ? error.message : 'Xuất báo cáo thất bại.'),
  })

  const breakdownRows = Array.isArray(reportQuery.data)
    ? reportQuery.data.map((item, index) => ({ ...item, key: `${item.campaignId ?? item.publisherId ?? 'row'}-${index}` }))
    : []
  const metric = isMetric(reportQuery.data) ? reportQuery.data : undefined
  const latestTask = taskQuery.data ?? exportTask

  const breakdownColumns: ColumnsType<ReportBreakdownView & { key: string }> = [
    {
      title: 'Campaign',
      dataIndex: 'campaignId',
      render: (value: string | null | undefined, row) => value ?? row.publisherId ?? 'Tổng hợp',
    },
    { title: 'Click', dataIndex: 'clicks', align: 'right' },
    { title: 'Conversion', dataIndex: 'conversions', align: 'right' },
    {
      title: 'Doanh thu',
      dataIndex: 'revenue',
      align: 'right',
      render: (value: number) => moneyFormatter.format(value),
    },
    {
      title: 'Hoa hồng',
      dataIndex: 'commission',
      align: 'right',
      render: (value: number) => moneyFormatter.format(value),
    },
  ]

  return (
    <>
      <div className="dashboard-toolbar">
        <div>
          <h1 className="page-title">Báo cáo</h1>
          <p className="page-subtitle">Xem báo cáo theo vai trò và tạo tác vụ xuất file bất đồng bộ.</p>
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
          <Button icon={<ReloadOutlined />} onClick={() => reportQuery.refetch()} loading={reportQuery.isFetching}>
            Tải lại
          </Button>
        </Space>
      </div>

      <Card style={{ marginTop: 16 }}>
        <Space wrap>
          <Select
            value={currentMode?.value}
            options={reportModes.map((mode) => ({ label: mode.label, value: mode.value }))}
            style={{ width: 280 }}
            onChange={setReportType}
          />
          <Select
            value={format}
            options={[
              { label: 'Excel', value: 'xlsx' },
              { label: 'CSV', value: 'csv' },
              { label: 'PDF', value: 'pdf' },
            ]}
            style={{ width: 140 }}
            onChange={setFormat}
          />
          <Button
            type="primary"
            icon={<DownloadOutlined />}
            onClick={() => exportMutation.mutate()}
            loading={exportMutation.isPending}
          >
            Xuất báo cáo
          </Button>
        </Space>
      </Card>

      {metric ? (
        <div className="metric-grid dashboard-metric-grid">
          <Card><Statistic title="Click" value={metric.clicks} /></Card>
          <Card><Statistic title="Conversion" value={metric.conversions} /></Card>
          <Card><Statistic title="Tỷ lệ chuyển đổi" value={metric.conversionRate} precision={2} suffix="%" /></Card>
          <Card><Statistic title="Doanh thu" value={metric.revenue} formatter={(value) => moneyFormatter.format(Number(value))} /></Card>
          <Card><Statistic title="Hoa hồng" value={metric.commission} formatter={(value) => moneyFormatter.format(Number(value))} /></Card>
          <Card><Statistic title="Nghi vấn" value={metric.suspiciousCount} /></Card>
        </div>
      ) : (
        <Card title="Bảng chi tiết" style={{ marginTop: 16 }}>
          <Table columns={breakdownColumns} dataSource={breakdownRows} loading={reportQuery.isLoading} pagination={false} />
        </Card>
      )}

      {latestTask ? (
        <Card title="Tác vụ xuất báo cáo mới nhất" style={{ marginTop: 16 }}>
          <Space direction="vertical">
            <Typography.Text>
              Task: <Typography.Text code>{latestTask.taskId}</Typography.Text>
            </Typography.Text>
            <Typography.Text>
              Loại báo cáo: <Typography.Text strong>{latestTask.reportType}</Typography.Text>
            </Typography.Text>
            <Typography.Text>
              Trạng thái: <Tag color={taskStatusColor[latestTask.status]}>{displayLabel(taskStatusLabels, latestTask.status)}</Tag>
            </Typography.Text>
            {latestTask.resultUrl ? (
              <Typography.Link href={latestTask.resultUrl} target="_blank" rel="noreferrer">
                Tải file kết quả
              </Typography.Link>
            ) : null}
            {latestTask.errorMessage ? <Typography.Text type="danger">{latestTask.errorMessage}</Typography.Text> : null}
          </Space>
        </Card>
      ) : null}
    </>
  )
}
