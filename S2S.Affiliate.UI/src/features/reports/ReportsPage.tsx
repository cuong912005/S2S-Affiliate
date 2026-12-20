import { BarChartOutlined, DownloadOutlined, ReloadOutlined, SearchOutlined } from '@ant-design/icons'
import { useMutation, useQuery } from '@tanstack/react-query'
import { Alert, App, Button, Card, Empty, Input, Progress, Select, Skeleton, Space, Switch, Table, Tabs, Tag, Typography } from 'antd'
import type { ColumnsType } from 'antd/es/table'
import dayjs from 'dayjs'
import { useMemo, useState } from 'react'

import { campaignsApi } from '../../api/campaignsApi'
import { reportsApi, type ExportTaskView, type ProductCategoryPerformanceView, type ProductPerformanceView, type ReportBreakdownView, type ReportMetricView, type ReportRangeRequest } from '../../api/reportsApi'
import { useAuth } from '../../auth/useAuth'
import { MetricCard } from '../../shared/components/MetricCard'
import type { MetricCardProps } from '../../shared/components/MetricCard'
import { QueryError } from '../../shared/components/QueryError'
import { ReportDateRange, type DateRange } from '../../shared/components/ReportDateRange'
import { displayLabel, taskStatusLabels } from '../../shared/constants/displayLabels'
import { currencyPrecision, formatCompact, formatNumber, formatPeriod, previousRange } from '../../shared/utils/format'
import { exportFormatOptions, exportFormatLabel, type ExportFormat } from '../../shared/utils/exportFile'
import { DistributionChart, MetricCharts, RankingChart } from './ReportCharts'
import { categoryShares, currencyRows, reportCards, reportCurrencies, type ReportData, type ReportKind } from './reportData'
import { RevenueReportsPage } from './RevenueReportsPage'

type ReportMode = {
  label: string
  value: string
  type: ReportKind
  load: (range: ReportRangeRequest) => Promise<ReportData>
}

const taskStatusColor: Record<ExportTaskView['status'], string> = { Pending: 'orange', Running: 'blue', Completed: 'green', Failed: 'red', Cancelled: 'default' }

function headlineReportCards(kind: ReportKind, cards: MetricCardProps[]) {
  return kind === 'metric' || kind === 'breakdown' ? cards.filter((card) => ['Lượt nhấp', 'Chuyển đổi', 'Doanh thu', 'Hoa hồng'].includes(card.title)) : cards
}

// Phạm vi chế độ báo cáo theo vai trò giúp UI không yêu cầu dữ liệu ngoài quyền truy cập.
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
        label: 'Hiệu quả hàng hóa',
        value: 'advertiser:products',
        type: 'products',
        load: reportsApi.getAdvertiserProductPerformance,
      },
      {
        label: 'Hiệu quả danh mục hàng hóa',
        value: 'advertiser:product-categories',
        type: 'categories',
        load: reportsApi.getAdvertiserProductCategoryPerformance,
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


export function ReportsPage() {
  return <Tabs defaultActiveKey="revenue" items={[
    { key: 'revenue', label: 'Báo cáo doanh thu', children: <RevenueReportsPage /> },
    { key: 'performance', label: 'Chỉ số hiệu quả', children: <PerformanceReportsPage /> },
  ]} />
}

function PerformanceReportsPage() {
  const { message } = App.useApp()
  const { currentUser } = useAuth()
  const reportModes = useMemo(() => getReportModes(currentUser?.role), [currentUser?.role])
  const [dateRange, setDateRange] = useState<DateRange>([dayjs().subtract(29, 'day'), dayjs()])
  const [reportType, setReportType] = useState(reportModes[0]?.value)
  const [campaignId, setCampaignId] = useState<string>()
  const [currency, setCurrency] = useState<string>()
  const [format, setFormat] = useState<ExportFormat>('xlsx')
  const [compare, setCompare] = useState(false)
  const [search, setSearch] = useState('')
  const [chartMetric, setChartMetric] = useState('revenue')
  const [exportTask, setExportTask] = useState<ExportTaskView | null>(null)
  const [exportPeriod, setExportPeriod] = useState('')
  const currentMode = reportModes.find((mode) => mode.value === reportType) ?? reportModes[0]
  const range: ReportRangeRequest = { fromDate: dateRange[0].format('YYYY-MM-DD'), toDate: dateRange[1].format('YYYY-MM-DD'), campaignId: currentUser?.role === 'Advertiser' ? campaignId : undefined }
  const priorRange = previousRange(range)
  const queryKey = ['report-page', currentUser?.userId, currentMode.value, range]

  const reportQuery = useQuery({ queryKey, queryFn: () => currentMode.load(range), enabled: Boolean(currentUser) })
  const comparisonQuery = useQuery({
    queryKey: ['report-page', currentUser?.userId, currentMode.value, priorRange],
    queryFn: () => currentMode.load(priorRange),
    enabled: compare && Boolean(currentUser),
  })
  const campaignsQuery = useQuery({
    queryKey: ['report-campaign-options', currentUser?.userId],
    queryFn: () => campaignsApi.search({ pageIndex: 1, pageSize: 100, sorts: [{ field: 'name', direction: 'Asc' }] }),
    enabled: currentUser?.role === 'Advertiser',
  })
  const taskQuery = useQuery({
    queryKey: ['export-task', exportTask?.taskId],
    queryFn: () => reportsApi.getExportTask(exportTask!.taskId),
    enabled: Boolean(exportTask?.taskId),
    refetchInterval: (query) => {
      const status = query.state.data?.status ?? exportTask?.status
      return status === 'Pending' || status === 'Running' ? 3000 : false
    },
  })
  const exportMutation = useMutation({
    mutationFn: (request: { reportType: string; range: ReportRangeRequest; format: ExportFormat }) => reportsApi.exportReport(request),
    onSuccess: (task, request) => {
      setExportTask(task)
      setExportPeriod(formatPeriod(request.range))
      message.success('Đã tiếp nhận yêu cầu xuất báo cáo.')
    },
    onError: () => message.error('Không thể xuất báo cáo. Vui lòng thử lại.'),
  })
  const downloadMutation = useMutation({
    mutationFn: (task: ExportTaskView) => reportsApi.downloadExport(task.taskId, task.format ?? 'csv'),
    onError: () => message.error('Không thể tải tệp. Tệp có thể đã hết hạn hoặc quyền báo cáo đã thay đổi.'),
  })
  const retryMutation = useMutation({
    mutationFn: (id: string) => reportsApi.retryExportTask(id),
    onSuccess: (task) => { setExportTask(task); void taskQuery.refetch() },
    onError: () => message.error('Không thể thử lại tác vụ xuất báo cáo.'),
  })

  const currencies = reportCurrencies(reportQuery.data)
  const selectedCurrency = currency && currencies.includes(currency) ? currency : currencies[0]
  const campaignNames = new Map(campaignsQuery.data?.items.map((campaign) => [campaign.id, campaign.name]))
  const campaignName = (row: ReportBreakdownView) => campaignNames.get(row.campaignId ?? '') ?? (row.campaignId ? `Chiến dịch ${row.campaignId.slice(0, 8)}` : row.publisherId ? `Nhà phân phối ${row.publisherId.slice(0, 8)}` : 'Tổng hợp')
  const breakdownRows = currentMode.type === 'breakdown' && Array.isArray(reportQuery.data) ? reportQuery.data as ReportBreakdownView[] : []
  const productRows = currentMode.type === 'products' && Array.isArray(reportQuery.data) ? currencyRows(reportQuery.data as ProductPerformanceView[], selectedCurrency) : []
  const categoryRows = currentMode.type === 'categories' && Array.isArray(reportQuery.data) ? categoryShares(currencyRows(reportQuery.data as ProductCategoryPerformanceView[], selectedCurrency)) : []
  const metric = reportQuery.data && !Array.isArray(reportQuery.data) ? reportQuery.data as ReportMetricView : undefined
  const cards = reportQuery.data ? reportCards(currentMode.type, reportQuery.data, selectedCurrency) : []
  const headlineCards = headlineReportCards(currentMode.type, cards)
  const previousCards = compare && comparisonQuery.data && !comparisonQuery.isError ? reportCards(currentMode.type, comparisonQuery.data, selectedCurrency) : []
  const latestTask = taskQuery.data ?? exportTask
  const exportBusy = latestTask?.status === 'Pending' || latestTask?.status === 'Running'
  const productReport = currentMode.type === 'products' || currentMode.type === 'categories'
  const normalize = (value: string) => value.toLocaleLowerCase('vi').normalize('NFD').replace(/[\u0300-\u036f]/g, '').replace(/đ/g, 'd')
  const matches = (...values: (string | null | undefined)[]) => normalize(values.filter(Boolean).join(' ')).includes(normalize(search.trim()))
  const formatProductMoney = (value: number) => formatNumber(value, currencyPrecision(selectedCurrency))
  const financial = (title: string, key: 'revenue' | 'commission' | 'productRevenue'): ColumnsType<ReportBreakdownView>[number] => ({
    title, dataIndex: key, align: 'right', width: 160, sorter: (a, b) => a[key] - b[key], render: (value: number) => formatNumber(value),
  })
  const breakdownColumns: ColumnsType<ReportBreakdownView> = [
    { title: 'Chiến dịch', key: 'campaign', width: 240, fixed: 'left', render: (_, row) => <div className="report-name"><strong>{campaignName(row)}</strong><span>{row.campaignId ?? row.publisherId}</span></div> },
    { title: 'Lượt nhấp', dataIndex: 'clicks', align: 'right', width: 120, sorter: (a, b) => a.clicks - b.clicks, render: (value) => formatNumber(value) },
    { title: 'Chuyển đổi', dataIndex: 'conversions', align: 'right', width: 120, sorter: (a, b) => a.conversions - b.conversions, render: (value) => formatNumber(value) },
    { title: 'Tỷ lệ chuyển đổi', key: 'rate', align: 'right', width: 160, render: (_, row) => `${formatNumber(row.clicks > 0 ? row.conversions / row.clicks * 100 : 0, 2)}%` },
    financial('Doanh thu', 'revenue'), financial('Hoa hồng', 'commission'),
    { title: 'Số lượng bán', dataIndex: 'unitsSold', align: 'right', width: 130, sorter: (a, b) => a.unitsSold - b.unitsSold, render: (value) => formatNumber(value) },
    { title: 'Mã hàng phát sinh', dataIndex: 'uniqueProducts', align: 'right', width: 150, render: (value) => formatNumber(value) },
    financial('Doanh thu hàng hóa', 'productRevenue'),
  ]
  const productColumns: ColumnsType<ProductPerformanceView> = [
    { title: 'Sản phẩm', key: 'product', width: 240, fixed: 'left', render: (_, row) => <div className="report-name"><strong>{row.productName}</strong><span>Mã hàng: {row.sku}</span></div> },
    { title: 'Danh mục', dataIndex: 'category', width: 150, render: (value) => value || 'Chưa phân loại' },
    { title: 'Đơn hàng', dataIndex: 'conversions', align: 'right', width: 110, sorter: (a, b) => a.conversions - b.conversions, render: (value) => formatNumber(value) },
    { title: 'Số lượng bán', dataIndex: 'unitsSold', align: 'right', width: 130, sorter: (a, b) => a.unitsSold - b.unitsSold, render: (value) => formatNumber(value) },
    { title: 'Doanh thu gộp', dataIndex: 'grossRevenue', align: 'right', width: 160, sorter: (a, b) => a.grossRevenue - b.grossRevenue, render: formatProductMoney },
    { title: 'Giảm giá', dataIndex: 'discountAmount', align: 'right', width: 130, render: formatProductMoney },
    { title: 'Doanh thu thuần', dataIndex: 'netRevenue', align: 'right', width: 170, defaultSortOrder: 'descend', sorter: (a, b) => a.netRevenue - b.netRevenue, render: (value) => <Typography.Text strong>{formatProductMoney(value)}</Typography.Text> },
    { title: 'Giá bình quân', dataIndex: 'averageUnitPrice', align: 'right', width: 150, render: (value) => formatNumber(value, 2) },
  ]
  const categoryColumns: ColumnsType<ProductCategoryPerformanceView> = [
    { title: 'Danh mục', dataIndex: 'category', width: 200, fixed: 'left', render: (value) => value === 'Chua phan loai' ? 'Chưa phân loại' : value },
    { title: 'Mã hàng', dataIndex: 'uniqueProducts', align: 'right', width: 100, render: (value) => formatNumber(value) },
    { title: 'Đơn hàng', dataIndex: 'conversions', align: 'right', width: 110, render: (value) => formatNumber(value) },
    { title: 'Số lượng bán', dataIndex: 'unitsSold', align: 'right', width: 130, sorter: (a, b) => a.unitsSold - b.unitsSold, render: (value) => formatNumber(value) },
    { title: 'Doanh thu gộp', dataIndex: 'grossRevenue', align: 'right', width: 160, render: formatProductMoney },
    { title: 'Giảm giá', dataIndex: 'discountAmount', align: 'right', width: 130, render: formatProductMoney },
    { title: 'Doanh thu thuần', dataIndex: 'netRevenue', align: 'right', width: 170, defaultSortOrder: 'descend', sorter: (a, b) => a.netRevenue - b.netRevenue, render: (value) => <Typography.Text strong>{formatProductMoney(value)}</Typography.Text> },
    { title: 'Tỷ trọng doanh thu', dataIndex: 'revenueShare', width: 170, render: (value) => <Progress percent={Number(value.toFixed(2))} size="small" strokeColor="#0f766e" /> },
  ]
  const rankingRows = productReport
    ? (currentMode.type === 'products' ? productRows.map((row) => ({ name: row.productName, value: row.netRevenue })) : categoryRows.map((row) => ({ name: row.category === 'Chua phan loai' ? 'Chưa phân loại' : row.category, value: row.netRevenue })))
    : breakdownRows.map((row) => ({ name: campaignName(row), value: chartMetric === 'revenue' ? row.revenue : row.conversions }))
  const categoryTotal = categoryRows.reduce((total, row) => total + row.netRevenue, 0)
  const categoryPie = [...rankingRows].sort((a, b) => b.value - a.value)
  const topCategories = categoryPie.slice(0, 5)
  const remaining = categoryPie.slice(5).reduce((total, row) => total + row.value, 0)
  if (remaining > 0) topCategories.push({ name: 'Danh mục khác', value: remaining })
  const tablePagination = { defaultPageSize: 10, showSizeChanger: true, showTotal: (total: number) => `Tổng ${formatNumber(total)} dòng` }

  return (
    <>
      <div className="dashboard-toolbar">
        <div><h1 className="page-title">Báo cáo hiệu quả</h1><p className="page-subtitle">Nắm bắt kết quả kinh doanh, so sánh các chỉ số và xem chi tiết theo từng nhóm dữ liệu.</p></div>
        <Space wrap><ReportDateRange value={dateRange} onChange={setDateRange} /><Button icon={<ReloadOutlined />} loading={reportQuery.isFetching} onClick={() => { void reportQuery.refetch(); if (compare) void comparisonQuery.refetch() }}>Làm mới</Button></Space>
      </div>

      <Card className="report-filter-card">
        <div className="report-filter-grid">
          <div className="report-filter-field"><label className="filter-label" htmlFor="report-type">Loại báo cáo</label><Select id="report-type" value={currentMode.value} options={reportModes.map((mode) => ({ label: mode.label, value: mode.value }))} onChange={(value) => { setReportType(value); setSearch('') }} /></div>
          {currentUser?.role === 'Advertiser' && <div className="report-filter-field"><label className="filter-label" htmlFor="report-campaign">Chiến dịch</label><Select id="report-campaign" allowClear showSearch placeholder="Tất cả chiến dịch" value={campaignId} loading={campaignsQuery.isLoading} options={campaignsQuery.data?.items.map((campaign) => ({ label: campaign.name, value: campaign.id })) ?? []} optionFilterProp="label" onChange={setCampaignId} /></div>}
          <div className="report-export-controls"><div><label className="filter-label" htmlFor="report-format">Định dạng</label><Select id="report-format" value={format} options={exportFormatOptions} onChange={setFormat} /></div><Button type="primary" icon={<DownloadOutlined />} disabled={!reportQuery.data || reportQuery.isError || exportBusy} loading={exportMutation.isPending} onClick={() => exportMutation.mutate({ reportType: currentMode.value, range, format })}>Xuất báo cáo</Button></div>
        </div>
      </Card>
      {campaignsQuery.isError && <Alert className="query-error" type="warning" showIcon title="Chưa tải được danh sách chiến dịch" action={<Button onClick={() => campaignsQuery.refetch()}>Thử lại</Button>} />}
      <div className="report-context">
        <div><h2>{currentMode.label}</h2><p>{formatPeriod(range)} · {dayjs(range.toDate).diff(dayjs(range.fromDate), 'day') + 1} ngày{productReport && selectedCurrency ? ` · Đơn vị: ${selectedCurrency}` : ''}</p></div>
        <Space wrap>
          {productReport && currencies.length > 1 && <Select aria-label="Loại tiền tệ" value={selectedCurrency} options={currencies.map((value) => ({ label: value, value }))} onChange={setCurrency} />}
          <Space><Switch size="small" checked={compare} onChange={setCompare} aria-label="So sánh với kỳ trước" /><Typography.Text type="secondary">So sánh kỳ trước</Typography.Text></Space>
        </Space>
      </div>
      {compare && <p className="report-note">Kỳ so sánh: {formatPeriod(priorRange)}{comparisonQuery.isFetching ? ' · Đang tải…' : ''}</p>}
      {comparisonQuery.isError && compare && <Alert className="query-error" type="warning" showIcon title="Chưa tải được kỳ so sánh" action={<Button onClick={() => comparisonQuery.refetch()}>Thử lại</Button>} />}
      {reportQuery.isError && <QueryError onRetry={() => reportQuery.refetch()} />}
      {reportQuery.isLoading ? <Card className="report-section"><Skeleton active paragraph={{ rows: 6 }} /></Card> : reportQuery.data ? <>
        <div className="metric-grid">
          {headlineCards.map((card) => <MetricCard key={card.title} {...card} icon={<BarChartOutlined />} previous={previousCards.find((previous) => previous.title === card.title)?.value} />)}
        </div>
        {metric && <div className="report-insights"><span>Tỷ lệ chuyển đổi <strong>{formatNumber(metric.conversionRate, 2)}%</strong></span><span>Đánh dấu gian lận <strong>{formatNumber(metric.suspiciousCount)}</strong></span><span>Sản phẩm đã bán <strong>{formatNumber(metric.unitsSold)}</strong></span></div>}
        {metric ? <MetricCharts metric={metric} /> : <div className="dashboard-chart-grid">
          <RankingChart title={currentMode.type === 'products' ? 'Sản phẩm có doanh thu cao nhất' : currentMode.type === 'categories' ? 'Xếp hạng danh mục' : 'Hiệu quả chiến dịch'} caption="Tối đa 8 nhóm dẫn đầu trong kỳ. Di chuột hoặc dùng phím để xem số liệu." rows={rankingRows} valueLabel={productReport ? 'Doanh thu thuần' : chartMetric === 'revenue' ? 'Doanh thu' : 'Chuyển đổi'} suffix={productReport ? selectedCurrency : undefined} extra={!productReport ? <Select aria-label="Chỉ số xếp hạng" value={chartMetric} onChange={setChartMetric} options={[{ label: 'Doanh thu', value: 'revenue' }, { label: 'Chuyển đổi', value: 'conversions' }]} /> : undefined} />
          {currentMode.type === 'categories'
            ? <DistributionChart title="Tỷ trọng doanh thu" caption={categoryRows.some((row) => row.netRevenue < 0) ? 'Có giá trị âm trong kỳ; xem tỷ trọng chi tiết trong bảng bên dưới.' : 'Tỷ trọng từng danh mục trong cùng loại tiền tệ.'} rows={categoryRows.some((row) => row.netRevenue < 0) ? [] : topCategories} centerValue={formatCompact(categoryTotal)} centerLabel={selectedCurrency ?? 'Doanh thu thuần'} suffix={selectedCurrency} />
            : <RankingChart title={productReport ? 'Số lượng sản phẩm đã bán' : 'Hoa hồng theo chiến dịch'} caption="Các nhóm dẫn đầu theo số liệu ghi nhận trong kỳ." rows={productReport ? productRows.map((row) => ({ name: row.productName, value: row.unitsSold })) : breakdownRows.map((row) => ({ name: campaignName(row), value: row.commission }))} valueLabel={productReport ? 'Số lượng' : 'Hoa hồng'} color="#5378c7" />}
        </div>}
        <Card title={metric ? 'Chi tiết chỉ số' : 'Dữ liệu chi tiết'} className="report-section report-table">
          {!metric && <div className="table-toolbar"><p>{productReport ? `Đơn vị tiền: ${selectedCurrency ?? '—'}` : 'Sắp xếp bằng cách chọn tiêu đề cột'} · Biểu đồ hiển thị toàn bộ kỳ</p><Input aria-label="Tìm trong báo cáo" allowClear prefix={<SearchOutlined />} placeholder="Tìm trong bảng dữ liệu…" value={search} onChange={(event) => setSearch(event.target.value)} /></div>}
          {metric ? <Table rowKey="title" pagination={false} size="middle" columns={[{ title: 'Chỉ số', dataIndex: 'title' }, { title: 'Giá trị', key: 'value', align: 'right', render: (_, row) => `${formatNumber(row.value, row.precision)}${row.suffix ?? ''}` }, { title: 'Ý nghĩa', dataIndex: 'hint' }]} dataSource={cards} scroll={{ x: 620 }} />
            : currentMode.type === 'products' ? <Table key={`products-${selectedCurrency}-${search}`} rowKey={(row) => `${row.productId ?? ''}:${row.sku}:${row.productName}:${row.category ?? ''}:${row.currency}`} columns={productColumns} dataSource={productRows.filter((row) => matches(row.sku, row.productName, row.category))} pagination={tablePagination} scroll={{ x: 1300 }} />
            : currentMode.type === 'categories' ? <Table key={`categories-${selectedCurrency}-${search}`} rowKey={(row) => `${row.category}:${row.currency}`} columns={categoryColumns} dataSource={categoryRows.filter((row) => matches(row.category === 'Chua phan loai' ? 'Chưa phân loại' : row.category))} pagination={tablePagination} scroll={{ x: 1250 }} />
            : <Table key={`breakdown-${search}`} rowKey={(row) => row.campaignId ?? row.publisherId ?? 'total'} columns={breakdownColumns} dataSource={breakdownRows.filter((row) => matches(campaignName(row), row.campaignId, row.publisherId))} pagination={tablePagination} scroll={{ x: 1450 }} />}
        </Card>
        <p className="report-note">{productReport ? 'Một đơn hàng có thể chứa nhiều sản phẩm hoặc danh mục; số đơn hàng ở từng dòng có thể trùng nhau. Tổng tiền và tỷ trọng hiển thị theo loại tiền đã chọn. Tệp xuất gồm toàn bộ dữ liệu theo loại báo cáo, chiến dịch và khoảng ngày.' : 'Doanh thu và hoa hồng gồm chuyển đổi đã duyệt, hoàn tiền một phần hoặc đã thanh toán. Đơn vị tiền theo dữ liệu nguồn. Lượt nhấp và chuyển đổi được thống kê theo ngày phát sinh.'}</p>
      </> : !reportQuery.isError && <Card className="empty-report"><Empty description="Chưa có dữ liệu báo cáo" /></Card>}
      {latestTask && <Card className="report-section report-export-card">
        <div className="export-status"><div><h3>Yêu cầu xuất báo cáo <Tag color={taskStatusColor[latestTask.status]}>{displayLabel(taskStatusLabels, latestTask.status)}</Tag></h3><p>{getReportModes(currentUser?.role).find((mode) => mode.value === latestTask.reportType)?.label ?? 'Báo cáo'} · {exportPeriod} · {exportFormatLabel(latestTask.format)}</p></div>{latestTask.status === 'Completed' && latestTask.canDownload && <Button type="primary" icon={<DownloadOutlined />} loading={downloadMutation.isPending} onClick={() => downloadMutation.mutate(latestTask)}>Tải {exportFormatLabel(latestTask.format)}</Button>}</div>
        {exportBusy && <p className="report-note">Báo cáo đang được chuẩn bị. Trạng thái sẽ tự cập nhật.</p>}
        {latestTask.status === 'Failed' && <Alert className="query-error" type="error" showIcon title="Xuất báo cáo thất bại" description="Có thể thử lại tác vụ với cùng phạm vi và mốc dữ liệu." action={<Button loading={retryMutation.isPending} onClick={() => retryMutation.mutate(latestTask.taskId)}>Thử lại tác vụ</Button>} />}
        {latestTask.status === 'Completed' && !latestTask.canDownload && <Alert type="warning" showIcon title="Tệp đã hết hạn hoặc không còn khả dụng. Hãy tạo yêu cầu xuất mới." />}
        {latestTask.asOf && <p className="report-note">Mốc dữ liệu: {dayjs(latestTask.asOf).format('DD/MM/YYYY HH:mm:ss')} · Tệp dùng UTC và tách riêng từng loại tiền tệ. Tệp có hiệu lực 24 giờ.</p>}
        {taskQuery.isError && <Alert className="query-error" type="warning" showIcon title="Chưa cập nhật được trạng thái xuất báo cáo" action={<Button onClick={() => taskQuery.refetch()}>Thử lại</Button>} />}
      </Card>}
    </>
  )
}
