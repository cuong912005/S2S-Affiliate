import { ArrowLeftOutlined, DownloadOutlined, FilterOutlined, ReloadOutlined } from '@ant-design/icons'
import { useMutation, useQuery } from '@tanstack/react-query'
import { Alert, App, Button, Card, Input, Select, Space, Table, Tag, Tooltip, Typography } from 'antd'
import type { TableProps } from 'antd'
import type { ColumnsType } from 'antd/es/table'
import dayjs from 'dayjs'
import utc from 'dayjs/plugin/utc'
import { useState } from 'react'
import {
  reportsApi, type ExportTaskView, type ReportRangeRequest, type RevenueAmounts,
  type RevenueGridRequest, type RevenueGridRow, type RevenueGroup,
} from '../../api/reportsApi'
import { useAuth } from '../../auth/useAuth'
import { ReportDateRange, type DateRange } from '../../shared/components/ReportDateRange'
import { conversionStatusLabels, displayLabel, taskStatusLabels } from '../../shared/constants/displayLabels'
import { formatNumber, formatPeriod } from '../../shared/utils/format'
import { exportFormatLabel, exportFormatOptions, type ExportFormat } from '../../shared/utils/exportFile'
import './RevenueReportsPage.css'

dayjs.extend(utc)

const modes = [
  { value: 'campaign-summary', label: 'Tổng hợp doanh thu theo chiến dịch', group: 'campaign', sort: 'revenue' },
  { value: 'publisher-summary', label: 'Tổng hợp doanh thu theo publisher', group: 'publisher', sort: 'revenue' },
  { value: 'campaign-detail', label: 'Chi tiết doanh thu chiến dịch', group: 'line', sort: 'campaign' },
  { value: 'publisher-detail', label: 'Chi tiết doanh thu publisher', group: 'line', sort: 'publisher' },
] as const

const groupOptions: { value: RevenueGroup; label: string }[] = [
  { value: 'campaign', label: 'Chiến dịch' },
  { value: 'publisher', label: 'Publisher' },
  { value: 'advertiser', label: 'Advertiser' },
  { value: 'campaign-publisher', label: 'Chiến dịch và publisher' },
  { value: 'order', label: 'Đơn hàng' },
  { value: 'product', label: 'Hàng hóa' },
  { value: 'line', label: 'Từng dòng hàng' },
]

const statuses = ['Pending', 'Approved', 'Rejected', 'Fraud', 'Paid', 'Cancelled', 'Refunded', 'PartiallyRefunded']
const statusOptions = statuses.map((status, index) => ({ value: index + 1, label: displayLabel(conversionStatusLabels, status) }))
const money = (amount: number) => new Intl.NumberFormat('vi-VN', { maximumFractionDigits: 2 }).format(amount)
const groupLabel = (group: RevenueGroup) => groupOptions.find((option) => option.value === group)?.label ?? ''

type Filters = Pick<RevenueGridRequest, 'campaign' | 'publisher' | 'advertiser' | 'order' | 'product' | 'currency' | 'status'> & { category?: string }
type Scope = Pick<ReportRangeRequest, 'campaignId' | 'publisherId' | 'advertiserId'>
type DrillView = {
  groupBy: RevenueGroup
  scope: Scope
  drill: Pick<RevenueGridRequest, 'conversionId' | 'productKey' | 'currency' | 'withoutPublisher'>
  sortBy: string
  descending: boolean
  label: string
}

function initialView(mode: typeof modes[number]): DrillView {
  return { groupBy: mode.group, scope: {}, drill: {}, sortBy: mode.sort, descending: mode.sort === 'revenue', label: '' }
}

const amountColumns: ColumnsType<RevenueAmounts> = [
  { title: 'Tiền tệ', dataIndex: 'currency', width: 95 },
  { title: 'Số đơn', dataIndex: 'orders', align: 'right', render: (value) => formatNumber(value) },
  { title: 'Đơn ghi nhận', dataIndex: 'recognizedOrders', align: 'right', render: (value) => formatNumber(value) },
  { title: 'Số lượng hàng', dataIndex: 'quantity', align: 'right', render: (value) => formatNumber(value) },
  { title: 'Giá trị còn lại', dataIndex: 'orderAmount', align: 'right', render: money },
  { title: 'Tiền hoàn', dataIndex: 'refundedAmount', align: 'right', render: money },
  { title: 'Doanh thu ghi nhận', dataIndex: 'revenue', align: 'right', render: (value) => <strong>{money(value)}</strong> },
  { title: 'Hoa hồng ghi nhận', dataIndex: 'commission', align: 'right', render: money },
]

export function RevenueReportsPage() {
  const { message } = App.useApp()
  const { currentUser } = useAuth()
  const [mode, setMode] = useState<typeof modes[number]>(modes[0])
  const [view, setView] = useState<DrillView>(() => initialView(modes[0]))
  const [history, setHistory] = useState<DrillView[]>([])
  const [dates, setDates] = useState<DateRange>([dayjs.utc().subtract(29, 'day'), dayjs.utc()])
  const [draft, setDraft] = useState<Filters>({})
  const [filters, setFilters] = useState<Filters>({})
  const [page, setPage] = useState(1)
  const [pageSize, setPageSize] = useState(50)
  const [format, setFormat] = useState<ExportFormat>('xlsx')
  const [task, setTask] = useState<ExportTaskView>()

  const { category, ...filterFields } = filters
  const range: ReportRangeRequest = {
    fromDate: dates[0].format('YYYY-MM-DD'), toDate: dates[1].format('YYYY-MM-DD'),
    productCategory: category, ...view.scope,
  }
  const request: RevenueGridRequest = {
    ...filterFields, ...view.drill, range, groupBy: view.groupBy, sortBy: view.sortBy,
    descending: view.descending, pageIndex: page, pageSize,
  }
  const grid = useQuery({
    queryKey: ['revenue-grid', currentUser?.userId, currentUser?.role, request],
    queryFn: () => reportsApi.getRevenueGrid(request),
    enabled: Boolean(currentUser),
  })
  const taskQuery = useQuery({
    queryKey: ['revenue-export', task?.taskId],
    queryFn: () => reportsApi.getExportTask(task!.taskId),
    enabled: Boolean(task),
    refetchInterval: (query) => ['Pending', 'Running'].includes(query.state.data?.status ?? task?.status ?? '') ? 3000 : false,
  })
  const exportMutation = useMutation({
    mutationFn: () => reportsApi.exportReport({
      reportType: `${currentUser?.role.toLowerCase()}:revenue-grid`, range, format, grid: request,
    }),
    onSuccess: (result) => { setTask(result); message.success('Đã tiếp nhận yêu cầu xuất báo cáo.') },
    onError: () => message.error('Không thể tạo yêu cầu xuất báo cáo.'),
  })
  const download = useMutation({
    mutationFn: (result: ExportTaskView) => reportsApi.downloadExport(result.taskId, result.format ?? 'csv'),
    onError: () => message.error('Không thể tải báo cáo.'),
  })
  const retry = useMutation({
    mutationFn: (id: string) => reportsApi.retryExportTask(id),
    onSuccess: (result) => { setTask(result); void taskQuery.refetch() },
    onError: () => message.error('Không thể thử lại tác vụ.'),
  })
  const latestTask = taskQuery.data ?? task
  const exporting = latestTask?.status === 'Pending' || latestTask?.status === 'Running'

  function applyFilters(next: Filters) {
    const normalized: Filters = Object.fromEntries(Object.entries(next).map(([key, value]) =>
      [key, typeof value === 'string' ? value.trim() || undefined : value]))
    setDraft(normalized)
    setFilters(normalized)
    setHistory([])
    setView({ ...view, scope: {}, drill: {}, label: '' })
    setPage(1)
  }

  function changeGroup(groupBy: RevenueGroup) {
    setView({ ...view, groupBy, sortBy: groupBy === 'line' ? 'date' : 'revenue', descending: true })
    setPage(1)
  }

  function drillDown(row: RevenueGridRow) {
    const scope = { ...view.scope }
    const drill = { ...view.drill, currency: row.currency }
    let label = groupLabel(view.groupBy)
    let next: RevenueGroup = 'order'
    switch (view.groupBy) {
      case 'campaign':
      case 'campaign-publisher':
        scope.campaignId = row.campaignId
        label = row.campaignName ?? label
        if (view.groupBy === 'campaign-publisher') {
          scope.publisherId = row.publisherId
          drill.withoutPublisher = !row.publisherId
          label += ` / ${row.publisherName ?? 'Chưa có publisher'}`
        }
        break
      case 'publisher':
        scope.publisherId = row.publisherId
        drill.withoutPublisher = !row.publisherId
        label = row.publisherName ?? label
        break
      case 'advertiser':
        scope.advertiserId = row.advertiserId
        label = row.advertiserName ?? label
        break
      case 'product':
        drill.productKey = row.productKey
        label = row.productName ?? label
        break
      case 'order':
      case 'line':
        drill.conversionId = row.conversionId
        label = row.orderId ?? label
        next = view.groupBy === 'order' ? 'line' : 'order'
        break
    }
    setHistory([...history, view])
    setView({ groupBy: next, scope, drill, sortBy: 'date', descending: true, label })
    setPage(1)
  }

  function goBack() {
    const previous = history.at(-1)
    if (!previous) return
    setView(previous)
    setHistory(history.slice(0, -1))
    setPage(1)
  }

  const sortColumn = (key: string) => ({
    key, sorter: true as const,
    sortOrder: view.sortBy === key ? (view.descending ? 'descend' as const : 'ascend' as const) : null,
  })
  const columns: ColumnsType<RevenueGridRow> = []
  const partnerColumns: ColumnsType<RevenueGridRow> = []
  const group = view.groupBy
  const orderLevel = group === 'order' || group === 'line'
  if (group === 'advertiser' || group === 'campaign' || group === 'campaign-publisher' || orderLevel)
    partnerColumns.push({ title: 'Advertiser', dataIndex: 'advertiserName', width: 170, ...sortColumn('advertiser') })
  if (group === 'campaign' || group === 'campaign-publisher' || orderLevel)
    partnerColumns.push({ title: 'Chiến dịch', dataIndex: 'campaignName', width: 220, ...sortColumn('campaign'),
      render: (name, row) => <span className="revenue-cell"><strong>{name}</strong><small>{row.campaignCode}</small></span> })
  if (group === 'publisher' || group === 'campaign-publisher' || orderLevel)
    partnerColumns.push({ title: 'Publisher', dataIndex: 'publisherName', width: 180, ...sortColumn('publisher') })
  if (partnerColumns.length) columns.push({ title: 'Đối tác và chiến dịch', children: partnerColumns })
  if (orderLevel) columns.push({
    title: 'Đơn hàng', children: [
      { title: 'Mã đơn', dataIndex: 'orderId', width: 180, ...sortColumn('order'),
        render: (id, row) => <Tooltip title={row.conversionId}><Button type="link" size="small" onClick={() => drillDown(row)}>{id}</Button></Tooltip> },
      { title: 'Ngày phát sinh (UTC)', dataIndex: 'convertedAt', width: 165, ...sortColumn('date'),
        render: (value) => value ? dayjs.utc(value).format('DD/MM/YYYY HH:mm') : '—' },
      { title: 'Trạng thái', dataIndex: 'conversionStatus', width: 160,
        render: (value: number) => <Tag color={[2, 5, 8].includes(value) ? 'green' : value === 1 ? 'gold' : 'default'}>{statusOptions.find((s) => s.value === value)?.label ?? '—'}</Tag> },
    ],
  })
  if (group === 'product' || group === 'line') {
    const products: ColumnsType<RevenueGridRow> = [
      { title: 'SKU', dataIndex: 'sku', width: 130, render: (value) => value || '—' },
      { title: 'Tên hàng', dataIndex: 'productName', width: 250, ...sortColumn('product') },
      { title: 'Danh mục', dataIndex: 'category', width: 140, render: (value) => value || '—' },
    ]
    if (group === 'line') {
      products.push(
        { title: 'SL', dataIndex: 'quantity', width: 90, align: 'right', ...sortColumn('quantity'), render: (value) => formatNumber(value) },
        { title: 'Tiền tệ hàng', dataIndex: 'itemCurrency', width: 110, render: (value) => value || '—' },
        ...([{ title: 'Đơn giá', dataIndex: 'unitPrice' }, { title: 'Giảm giá', dataIndex: 'discountAmount' }, { title: 'Thành tiền hàng', dataIndex: 'lineAmount' }] as const)
          .map((column) => ({ ...column, width: 140, align: 'right' as const, render: (value: number | null) => value == null ? '—' : money(value) })),
      )
    }
    columns.push({ title: 'Hàng hóa', children: products })
  }
  const financialColumns: ColumnsType<RevenueGridRow> = [
    { title: 'Tiền tệ đơn', dataIndex: 'currency', width: 110, ...sortColumn('currency') },
  ]
  if (group !== 'line') financialColumns.push(
    { title: 'Số đơn', dataIndex: 'orders', width: 110, align: 'right', ...sortColumn('orders'), render: (value) => formatNumber(value) },
    { title: 'Đơn ghi nhận', dataIndex: 'recognizedOrders', width: 125, align: 'right', ...sortColumn('recognizedOrders'), render: (value) => formatNumber(value) },
    { title: 'Số lượng hàng', dataIndex: 'quantity', width: 130, align: 'right', ...sortColumn('quantity'), render: (value) => formatNumber(value) },
  )
  financialColumns.push(...([
    { title: 'Giá trị còn lại', dataIndex: 'orderAmount' },
    { title: 'Tiền hoàn', dataIndex: 'refundedAmount' },
    { title: 'Doanh thu ghi nhận', dataIndex: 'revenue' },
    { title: 'Hoa hồng ghi nhận', dataIndex: 'commission' },
  ] as const).map((column) => ({
    ...column, width: 160, align: 'right' as const, ...sortColumn(column.dataIndex),
    render: (value: number) => column.dataIndex === 'revenue' ? <strong>{money(value)}</strong> : money(value),
  })))
  columns.push({ title: group === 'line' ? 'Tài chính phân bổ theo dòng hàng' : 'Tài chính', children: financialColumns })
  columns.push({ title: 'Thao tác', fixed: 'right', width: 115,
    render: (_, row) => <Button type="link" size="small" onClick={() => drillDown(row)}>{group === 'order' ? 'Xem hàng' : group === 'line' ? 'Xem đơn' : 'Xem các đơn'}</Button> })

  const changeTable: TableProps<RevenueGridRow>['onChange'] = (pagination, _, sorter, extra) => {
    if (extra.action === 'sort') {
      const active = Array.isArray(sorter) ? sorter[0] : sorter
      setView({ ...view, sortBy: active.order ? String(active.columnKey) : 'revenue', descending: active.order ? active.order === 'descend' : true })
      setPage(1)
      return
    }
    setPageSize(pagination.pageSize ?? 50)
    setPage(pagination.current ?? 1)
  }

  return <>
    <div className="dashboard-toolbar">
      <div><h1 className="page-title">Báo cáo doanh thu</h1><p className="page-subtitle">Theo dõi doanh thu, hoa hồng và đối chiếu từng đơn hàng trong kỳ.</p></div>
      <Space wrap><ReportDateRange value={dates} utcDates onChange={(next) => { setDates(next); setPage(1) }} />
        <Button icon={<ReloadOutlined />} loading={grid.isFetching} onClick={() => void grid.refetch()}>Làm mới</Button></Space>
    </div>
    <Card className="revenue-filter-card">
      <div className="revenue-mode-bar">
        <div><label className="filter-label" htmlFor="revenue-type">Loại báo cáo</label>
          <Select id="revenue-type" value={mode.value} options={modes.map(({ value, label }) => ({ value, label }))}
            onChange={(value) => { const selected = modes.find((m) => m.value === value)!; setMode(selected); setView(initialView(selected)); setHistory([]); setPage(1) }} />
        </div>
        <div><label className="filter-label" htmlFor="revenue-group">Nhóm dữ liệu</label>
          <Select id="revenue-group" value={group} options={groupOptions} onChange={changeGroup} />
        </div>
        <Space wrap className="revenue-export-actions">
          <Select aria-label="Định dạng xuất" value={format} options={exportFormatOptions} onChange={setFormat} />
          <Button icon={<DownloadOutlined />} type="primary" disabled={!grid.data || grid.isError || exporting} loading={exportMutation.isPending} onClick={() => exportMutation.mutate()}>Xuất báo cáo</Button>
        </Space>
      </div>
      <form onSubmit={(event) => { event.preventDefault(); applyFilters(draft) }}>
        <div className="revenue-filter-grid">
          {([
            ['campaign', 'Chiến dịch', 'Tên hoặc mã chiến dịch'],
            ['advertiser', 'Advertiser', 'Tên hoặc mã đối tác'],
            ['publisher', 'Publisher', 'Tên hoặc mã đối tác'],
            ['order', 'Mã đơn hàng', 'Nhập mã đơn'],
            ['product', 'Hàng hóa', 'Tên hàng hoặc SKU'],
            ['category', 'Danh mục', 'Tên danh mục chính xác'],
            ['currency', 'Tiền tệ đơn', 'VD: VND, USD'],
          ] as const).map(([key, label, placeholder]) => <div key={key}>
            <label className="filter-label" htmlFor={`revenue-${key}`}>{label}</label>
            <Input id={`revenue-${key}`} allowClear value={draft[key] ?? ''} placeholder={placeholder}
              onChange={(event) => setDraft({ ...draft, [key]: (key === 'currency' ? event.target.value.toUpperCase() : event.target.value) || undefined })} />
          </div>)}
          <div><label className="filter-label" htmlFor="revenue-status">Trạng thái đơn</label>
            <Select id="revenue-status" allowClear placeholder="Tất cả trạng thái" value={draft.status}
              options={statusOptions} onChange={(status) => setDraft({ ...draft, status })} /></div>
        </div>
        <Space wrap className="revenue-filter-actions">
          <Button htmlType="submit" type="primary" icon={<FilterOutlined />}>Áp dụng bộ lọc</Button>
          <Button onClick={() => applyFilters({})}>Xóa bộ lọc</Button>
        </Space>
      </form>
    </Card>
    <div className="report-context">
      <div><h2>{mode.label}</h2><p>{formatPeriod(range)} · UTC · {groupLabel(group)}</p></div>
      <Typography.Text type="secondary">{grid.data?.latestProjectedAt
        ? `Bản ghi mới nhất được đồng bộ lúc ${dayjs.utc(grid.data.latestProjectedAt).format('DD/MM/YYYY HH:mm:ss')} UTC`
        : 'Dữ liệu cập nhật bất đồng bộ'}</Typography.Text>
    </div>
    {history.length > 0 && <div className="revenue-drill">
      <Button icon={<ArrowLeftOutlined />} onClick={goBack}>Quay lại</Button>
      <Typography.Text strong>{[...history.map((item) => item.label), view.label].filter(Boolean).join(' / ')} · {view.drill.currency}</Typography.Text>
    </div>}
    {grid.isError && <Alert type="error" showIcon title="Chưa tải được dữ liệu báo cáo" action={<Button onClick={() => void grid.refetch()}>Thử lại</Button>} />}
    <Card className="report-section" title="Tổng trong phạm vi đã lọc">
      <Table<RevenueAmounts> size="small" rowKey="currency" pagination={false} columns={amountColumns}
        loading={grid.isLoading} dataSource={grid.data?.totals ?? []} scroll={{ x: 1000 }} />
    </Card>
    <Card className="report-section revenue-grid-card" title={`Dữ liệu theo ${groupLabel(group).toLocaleLowerCase('vi')}`}
      extra={<Typography.Text type="secondary">{formatNumber(grid.data?.totalRows ?? 0)} dòng</Typography.Text>}>
      <Table<RevenueGridRow> rowKey="key" size="small" columns={columns} dataSource={grid.data?.items ?? []}
        loading={grid.isFetching} scroll={{ x: 'max-content', y: 560 }} onChange={changeTable}
        pagination={{ current: page, pageSize, total: grid.data?.totalRows ?? 0, showSizeChanger: true, pageSizeOptions: [20, 50, 100, 200], showTotal: (total) => `Tổng ${formatNumber(total)} dòng` }}
        locale={{ emptyText: 'Chưa có dữ liệu trong kỳ và bộ lọc đã chọn' }} />
      <p className="report-note">Doanh thu và hoa hồng ghi nhận từ đơn đã duyệt, đã thanh toán hoặc hoàn một phần. Tiền cấp đơn được phân bổ theo giá trị hàng cùng tiền tệ. Số đơn ở các nhóm hàng có thể trùng; tổng kỳ đếm đơn duy nhất. Các thay đổi nghiệp vụ có thể xuất hiện sau khi đồng bộ.</p>
    </Card>
    {latestTask && <Card className="report-section" title={<Space>Xuất báo cáo <Tag>{displayLabel(taskStatusLabels, latestTask.status)}</Tag></Space>}>
      <Space wrap>
        <span>{exportFormatLabel(latestTask.format)} · {latestTask.asOf ? dayjs.utc(latestTask.asOf).format('DD/MM/YYYY HH:mm:ss') + ' UTC' : ''}</span>
        {exporting && <Typography.Text type="secondary">Đang chuẩn bị tệp…</Typography.Text>}
        {latestTask.canDownload && <Button icon={<DownloadOutlined />} loading={download.isPending} onClick={() => download.mutate(latestTask)}>Tải báo cáo</Button>}
        {latestTask.status === 'Failed' && <Button loading={retry.isPending} onClick={() => retry.mutate(latestTask.taskId)}>Thử lại</Button>}
        {latestTask.status === 'Completed' && !latestTask.canDownload && <Typography.Text type="warning">Tệp không còn khả dụng.</Typography.Text>}
        {taskQuery.isError && <Button onClick={() => void taskQuery.refetch()}>Cập nhật trạng thái</Button>}
      </Space>
    </Card>}
  </>
}
