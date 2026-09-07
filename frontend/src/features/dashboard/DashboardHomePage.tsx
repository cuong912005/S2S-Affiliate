import {
  ApiOutlined,
  BarChartOutlined,
  DollarOutlined,
  PercentageOutlined,
  ReloadOutlined,
  SafetyCertificateOutlined,
} from '@ant-design/icons'
import { useQuery } from '@tanstack/react-query'
import { Alert, Button, Card, DatePicker, Empty, Space, Spin, Statistic, Table, Tag, Typography } from 'antd'
import type { ColumnsType } from 'antd/es/table'
import dayjs, { type Dayjs } from 'dayjs'
import { useMemo, useState } from 'react'
import {
  Bar,
  BarChart,
  CartesianGrid,
  Cell,
  Legend,
  Pie,
  PieChart,
  ResponsiveContainer,
  Tooltip,
  XAxis,
  YAxis,
} from 'recharts'

import { reportsApi, type ReportBreakdownView, type ReportMetricView, type ReportRangeRequest } from '../../api/reportsApi'
import { useAuth } from '../../auth/useAuth'
import { displayLabel, roleLabels } from '../../shared/constants/displayLabels'

type DashboardData = {
  title: string
  description: string
  primary: ReportMetricView
  secondary?: ReportMetricView
  tertiary?: ReportMetricView
  quaternary?: ReportMetricView
  breakdown: ReportBreakdownView[]
}

type MetricCardConfig = {
  title: string
  value: number
  prefix: React.ReactNode
  suffix?: string
  precision?: number
}

const moneyFormatter = new Intl.NumberFormat('vi-VN', {
  maximumFractionDigits: 0,
})

const chartColors = ['#2563eb', '#059669', '#f59e0b', '#dc2626']

function emptyMetric(): ReportMetricView {
  return {
    clicks: 0,
    conversions: 0,
    conversionRate: 0,
    revenue: 0,
    commission: 0,
    suspiciousCount: 0,
    unitsSold: 0,
    productRevenue: 0,
    uniqueProducts: 0,
  }
}

function buildRange(dateRange: [Dayjs, Dayjs]): ReportRangeRequest {
  return {
    fromDate: dateRange[0].format('YYYY-MM-DD'),
    toDate: dateRange[1].format('YYYY-MM-DD'),
  }
}

async function loadDashboardData(role: string | undefined, range: ReportRangeRequest): Promise<DashboardData> {
  if (role === 'Admin') {
    const [overview, fraud, revenue, audit] = await Promise.all([
      reportsApi.getAdminOverview(range),
      reportsApi.getAdminFraud(range),
      reportsApi.getAdminRevenue(range),
      reportsApi.getAdminAuditSummary(range),
    ])

    return {
      title: 'Tổng quan quản trị viên',
      description: 'Theo dõi toàn bộ click, chuyển đổi, doanh thu, hoa hồng và cảnh báo gian lận.',
      primary: overview,
      secondary: fraud,
      tertiary: revenue,
      quaternary: audit,
      breakdown: [
        toBreakdownRow('Tổng quan', overview),
        toBreakdownRow('Gian lận', fraud),
        toBreakdownRow('Doanh thu', revenue),
        toBreakdownRow('Nhật ký thao tác', audit),
      ],
    }
  }

  if (role === 'Advertiser') {
    const [campaignPerformance, conversions, reconciliation] = await Promise.all([
      reportsApi.getAdvertiserCampaignPerformance(range),
      reportsApi.getAdvertiserConversions(range),
      reportsApi.getAdvertiserReconciliation(range),
    ])
    const primary = sumBreakdown(campaignPerformance)

    return {
      title: 'Tổng quan nhà quảng cáo',
      description: 'Theo dõi hiệu quả chiến dịch, chuyển đổi và đối soát của nhà quảng cáo.',
      primary,
      secondary: conversions,
      tertiary: reconciliation,
      breakdown: campaignPerformance,
    }
  }

  const [performance, earnings] = await Promise.all([
    reportsApi.getPublisherPerformance(range),
    reportsApi.getPublisherEarnings(range),
  ])

  return {
    title: 'Tổng quan nhà phân phối',
    description: 'Theo dõi hiệu quả liên kết theo dõi, chuyển đổi và thu nhập hoa hồng.',
    primary: performance,
    secondary: earnings,
    breakdown: [toBreakdownRow('Hiệu quả', performance), toBreakdownRow('Thu nhập', earnings)],
  }
}

function toBreakdownRow(label: string, metric: ReportMetricView): ReportBreakdownView {
  return {
    campaignId: label,
    clicks: metric.clicks,
    conversions: metric.conversions,
    revenue: metric.revenue,
    commission: metric.commission,
    unitsSold: metric.unitsSold,
    productRevenue: metric.productRevenue,
    uniqueProducts: metric.uniqueProducts,
  }
}

function sumBreakdown(items: ReportBreakdownView[]): ReportMetricView {
  const total = items.reduce(
    (sum, item) => ({
      clicks: sum.clicks + item.clicks,
      conversions: sum.conversions + item.conversions,
      revenue: sum.revenue + item.revenue,
      commission: sum.commission + item.commission,
      unitsSold: sum.unitsSold + item.unitsSold,
      productRevenue: sum.productRevenue + item.productRevenue,
      uniqueProducts: sum.uniqueProducts + item.uniqueProducts,
    }),
    { clicks: 0, conversions: 0, revenue: 0, commission: 0, unitsSold: 0, productRevenue: 0, uniqueProducts: 0 },
  )

  return {
    ...total,
    conversionRate: total.clicks > 0 ? (total.conversions / total.clicks) * 100 : 0,
    suspiciousCount: 0,
    unitsSold: total.unitsSold,
    productRevenue: total.productRevenue,
    uniqueProducts: total.uniqueProducts,
  }
}

function buildMetricCards(data: DashboardData | undefined): MetricCardConfig[] {
  const metric = data?.primary ?? emptyMetric()
  const fraudMetric = data?.secondary ?? emptyMetric()

  return [
    {
      title: 'Click',
      value: metric.clicks,
      prefix: <ApiOutlined />,
    },
    {
      title: 'Conversion',
      value: metric.conversions,
      prefix: <SafetyCertificateOutlined />,
    },
    {
      title: 'Tỷ lệ chuyển đổi',
      value: metric.conversionRate,
      prefix: <PercentageOutlined />,
      suffix: '%',
      precision: 2,
    },
    {
      title: 'Hoa hồng',
      value: metric.commission,
      prefix: <DollarOutlined />,
    },
    {
      title: 'Doanh thu',
      value: metric.revenue,
      prefix: <BarChartOutlined />,
    },
    {
      title: 'Nghi vấn gian lận',
      value: Math.max(metric.suspiciousCount, fraudMetric.suspiciousCount),
      prefix: <SafetyCertificateOutlined />,
    },
  ]
}

const breakdownColumns: ColumnsType<ReportBreakdownView & { key: string }> = [
  {
    title: 'Nhóm dữ liệu',
    dataIndex: 'campaignId',
    render: (value: string | null | undefined, row) => value ?? row.publisherId ?? 'Tổng hợp',
  },
  {
    title: 'Click',
    dataIndex: 'clicks',
    align: 'right',
  },
  {
    title: 'Conversion',
    dataIndex: 'conversions',
    align: 'right',
  },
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

export function DashboardHomePage() {
  const { currentUser } = useAuth()
  const [dateRange, setDateRange] = useState<[Dayjs, Dayjs]>([dayjs().subtract(29, 'day'), dayjs()])
  const range = useMemo(() => buildRange(dateRange), [dateRange])

  const dashboardQuery = useQuery({
    queryKey: ['dashboard', currentUser?.role, range.fromDate, range.toDate],
    queryFn: () => loadDashboardData(currentUser?.role, range),
    enabled: Boolean(currentUser?.role),
  })

  const metricCards = buildMetricCards(dashboardQuery.data)
  const breakdownRows = (dashboardQuery.data?.breakdown ?? []).map((item, index) => ({
    ...item,
    key: `${item.campaignId ?? item.publisherId ?? 'row'}-${index}`,
  }))
  const chartRows = breakdownRows.length > 0 ? breakdownRows : [toBreakdownRow('Chưa có dữ liệu', emptyMetric())]
  const pieRows = [
    { name: 'Conversion', value: dashboardQuery.data?.primary.conversions ?? 0 },
    { name: 'Nghi vấn', value: dashboardQuery.data?.primary.suspiciousCount ?? 0 },
  ]

  return (
    <>
      <div className="dashboard-toolbar">
        <div>
          <h1 className="page-title">{dashboardQuery.data?.title ?? 'Tổng quan hệ thống'}</h1>
          <p className="page-subtitle">
            {dashboardQuery.data?.description ?? 'Nạp dữ liệu dashboard theo vai trò và khoảng ngày đang chọn.'}
          </p>
        </div>
        <Space wrap>
          <Tag color="blue">{displayLabel(roleLabels, currentUser?.role)}</Tag>
          <DatePicker.RangePicker
            value={dateRange}
            allowClear={false}
            onChange={(value) => {
              if (value?.[0] && value[1]) {
                setDateRange([value[0], value[1]])
              }
            }}
          />
          <Button icon={<ReloadOutlined />} onClick={() => dashboardQuery.refetch()} loading={dashboardQuery.isFetching}>
            Tải lại
          </Button>
        </Space>
      </div>

      {dashboardQuery.isError ? (
        <Alert
          style={{ marginTop: 16 }}
          type="warning"
          showIcon
          message="Chưa tải được dữ liệu dashboard"
          description="Kiểm tra Core Dashboard API, token đăng nhập và quyền báo cáo của tài khoản hiện tại."
        />
      ) : null}

      <Spin spinning={dashboardQuery.isLoading}>
        <div className="metric-grid dashboard-metric-grid">
          {metricCards.map((metric) => (
            <Card key={metric.title}>
              <Statistic
                title={metric.title}
                value={metric.value}
                prefix={metric.prefix}
                suffix={metric.suffix}
                precision={metric.precision}
                formatter={(value) =>
                  metric.suffix ? `${value}` : typeof value === 'number' ? moneyFormatter.format(value) : value
                }
              />
            </Card>
          ))}
        </div>

        <div className="dashboard-chart-grid">
          <Card title="Hiệu quả theo nhóm">
            {breakdownRows.length === 0 ? (
              <Empty description="Chưa có dữ liệu chi tiết" />
            ) : (
              <ResponsiveContainer width="100%" height={300}>
                <BarChart data={chartRows}>
                  <CartesianGrid strokeDasharray="3 3" />
                  <XAxis dataKey="campaignId" tick={{ fontSize: 12 }} />
                  <YAxis />
                  <Tooltip formatter={(value) => moneyFormatter.format(Number(value))} />
                  <Legend />
                  <Bar dataKey="clicks" name="Click" fill="#2563eb" />
                  <Bar dataKey="conversions" name="Conversion" fill="#059669" />
                </BarChart>
              </ResponsiveContainer>
            )}
          </Card>

          <Card title="Trạng thái chuyển đổi">
            <ResponsiveContainer width="100%" height={300}>
              <PieChart>
                <Pie data={pieRows} dataKey="value" nameKey="name" innerRadius={64} outerRadius={100} label>
                  {pieRows.map((entry, index) => (
                    <Cell key={entry.name} fill={chartColors[index % chartColors.length]} />
                  ))}
                </Pie>
                <Tooltip />
                <Legend />
              </PieChart>
            </ResponsiveContainer>
          </Card>
        </div>

        <Card title="Bảng tổng hợp" style={{ marginTop: 16 }}>
          <Table columns={breakdownColumns} dataSource={breakdownRows} pagination={false} size="middle" />
        </Card>

        <Card style={{ marginTop: 16 }}>
          <Typography.Text type="secondary">
            Dữ liệu lấy từ Dashboard API theo vai trò hiện tại. Các màn hình chi tiết chiến dịch, chuyển đổi, hóa đơn
            và báo cáo dùng chung cách lọc theo khoảng ngày.
          </Typography.Text>
        </Card>
      </Spin>
    </>
  )
}
