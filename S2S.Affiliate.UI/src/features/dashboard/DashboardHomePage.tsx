import { ArrowRightOutlined, BarChartOutlined, DollarOutlined, LinkOutlined, PercentageOutlined, ReloadOutlined, SafetyCertificateOutlined } from '@ant-design/icons'
import { useQuery } from '@tanstack/react-query'
import { Button, Card, Skeleton, Space, Table, Tag } from 'antd'
import type { ColumnsType } from 'antd/es/table'
import dayjs from 'dayjs'
import { useState } from 'react'
import { useNavigate } from 'react-router-dom'

import { campaignsApi } from '../../api/campaignsApi'
import { reportsApi, type ReportBreakdownView, type ReportRangeRequest } from '../../api/reportsApi'
import { useAuth } from '../../auth/useAuth'
import { MetricCard } from '../../shared/components/MetricCard'
import { QueryError } from '../../shared/components/QueryError'
import { ReportDateRange, type DateRange } from '../../shared/components/ReportDateRange'
import { displayLabel, roleLabels } from '../../shared/constants/displayLabels'
import { appRoutes } from '../../shared/constants/routes'
import { formatNumber } from '../../shared/utils/format'
import { MetricCharts, RankingChart } from '../reports/ReportCharts'
import { reportCards } from '../reports/reportData'

// Chọn số liệu và lối tắt theo vai trò để tổng quan giữ đúng phạm vi công việc của người dùng.
export function DashboardHomePage() {
  const { currentUser, hasPermission, hasAnyPermission } = useAuth()
  const navigate = useNavigate()
  const [dateRange, setDateRange] = useState<DateRange>([dayjs().subtract(29, 'day'), dayjs()])
  const range: ReportRangeRequest = { fromDate: dateRange[0].format('YYYY-MM-DD'), toDate: dateRange[1].format('YYYY-MM-DD') }
  const canReport = hasAnyPermission(['reports.admin', 'reports.advertiser', 'reports.publisher'])
  const dashboardQuery = useQuery({
    queryKey: ['dashboard', currentUser?.userId, currentUser?.role, range],
    queryFn: () => currentUser?.role === 'Admin' ? reportsApi.getAdminOverview(range) : currentUser?.role === 'Advertiser' ? reportsApi.getAdvertiserConversions(range) : reportsApi.getPublisherPerformance(range),
    enabled: Boolean(currentUser) && canReport,
  })
  const breakdownQuery = useQuery({
    queryKey: ['dashboard-campaigns', currentUser?.userId, range],
    queryFn: () => reportsApi.getAdvertiserCampaignPerformance(range),
    enabled: currentUser?.role === 'Advertiser' && canReport,
  })
  const campaignsQuery = useQuery({
    queryKey: ['report-campaign-options', currentUser?.userId],
    queryFn: () => campaignsApi.search({ pageIndex: 1, pageSize: 100, sorts: [{ field: 'name', direction: 'Asc' }] }),
    enabled: currentUser?.role === 'Advertiser' && hasPermission('campaigns.read'),
  })
  const campaignNames = new Map(campaignsQuery.data?.items.map((campaign) => [campaign.id, campaign.name]))
  const campaignName = (row: ReportBreakdownView) => campaignNames.get(row.campaignId ?? '') ?? `Chiến dịch ${row.campaignId?.slice(0, 8) ?? '—'}`
  const rows = breakdownQuery.data ?? []
  const cards = dashboardQuery.data ? reportCards('metric', dashboardQuery.data).slice(0, 6) : []
  const icons = [<LinkOutlined />, <SafetyCertificateOutlined />, <PercentageOutlined />, <BarChartOutlined />, <DollarOutlined />, <SafetyCertificateOutlined />]
  const columns: ColumnsType<ReportBreakdownView> = [
    { title: 'Chiến dịch', dataIndex: 'campaignId', width: 220, render: (_, row) => <div className="report-name"><strong>{campaignName(row)}</strong><span>{row.campaignId}</span></div> },
    { title: 'Lượt nhấp', dataIndex: 'clicks', align: 'right', width: 120, render: (value) => formatNumber(value) },
    { title: 'Chuyển đổi', dataIndex: 'conversions', align: 'right', width: 120, render: (value) => formatNumber(value) },
    { title: 'Doanh thu', dataIndex: 'revenue', align: 'right', width: 150, sorter: (a, b) => a.revenue - b.revenue, render: (value) => formatNumber(value) },
    { title: 'Hoa hồng', dataIndex: 'commission', align: 'right', width: 150, render: (value) => formatNumber(value) },
  ]
  const refresh = () => { void dashboardQuery.refetch(); if (currentUser?.role === 'Advertiser') void breakdownQuery.refetch() }

  return <>
    <div className="dashboard-toolbar">
      <div className="dashboard-welcome"><Tag color="cyan">{displayLabel(roleLabels, currentUser?.role)}</Tag><h1 className="page-title">Tổng quan hiệu quả</h1><p className="page-subtitle">Theo dõi lượt nhấp, chuyển đổi, doanh thu và hoa hồng để nắm bắt hiệu quả trong kỳ.</p></div>
      <Space wrap><ReportDateRange value={dateRange} onChange={setDateRange} /><Button icon={<ReloadOutlined />} onClick={refresh} loading={dashboardQuery.isFetching || breakdownQuery.isFetching}>Làm mới</Button></Space>
    </div>
    {dashboardQuery.isError && <QueryError onRetry={refresh} />}
    {dashboardQuery.isLoading ? <Card><Skeleton active paragraph={{ rows: 6 }} /></Card> : dashboardQuery.data ? <>
      <div className="metric-grid dashboard-metric-grid">{cards.map((card, index) => <MetricCard key={card.title} {...card} icon={icons[index]} />)}</div>
      <MetricCharts metric={dashboardQuery.data} />
      {currentUser?.role === 'Advertiser' && <>
        {breakdownQuery.isError && <QueryError onRetry={() => breakdownQuery.refetch()} />}
        <div className="report-section"><RankingChart title="Chiến dịch dẫn đầu" caption="Tối đa 8 chiến dịch có doanh thu cao nhất trong kỳ." rows={rows.map((row) => ({ name: campaignName(row), value: row.revenue }))} valueLabel="Doanh thu" /></div>
        <Card title="Hiệu quả theo chiến dịch" className="report-section"><Table columns={columns} dataSource={rows} rowKey={(row) => row.campaignId ?? 'total'} loading={breakdownQuery.isLoading} pagination={{ pageSize: 5, showSizeChanger: false }} scroll={{ x: 800 }} /></Card>
      </>}
      <p className="report-note">Doanh thu và hoa hồng gồm chuyển đổi đã duyệt, hoàn tiền một phần hoặc đã thanh toán. Chuyển đổi đánh dấu gian lận là một phần của tổng chuyển đổi.</p>
    </> : !canReport && <Card>Bạn có thể truy cập các chức năng được cấp quyền từ thanh điều hướng.</Card>}
    <div className="quick-links">
      {canReport && <Button icon={<ArrowRightOutlined />} onClick={() => navigate(appRoutes.reports)}>Xem báo cáo chi tiết</Button>}
      {hasPermission('conversions.read') && <Button onClick={() => navigate(appRoutes.conversions)}>Kiểm tra chuyển đổi</Button>}
      {hasPermission('campaigns.read') && <Button onClick={() => navigate(appRoutes.campaigns)}>Quản lý chiến dịch</Button>}
    </div>
  </>
}
