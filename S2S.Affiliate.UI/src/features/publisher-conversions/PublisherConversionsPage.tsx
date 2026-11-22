import { EyeOutlined, ReloadOutlined } from '@ant-design/icons'
import { useQuery } from '@tanstack/react-query'
import { Alert, Button, Card, Descriptions, Input, Modal, Select, Space, Table, Tag, Timeline, Typography } from 'antd'
import type { ColumnsType } from 'antd/es/table'
import { useState } from 'react'
import { Link } from 'react-router-dom'
import { publisherConversionsApi, type PublisherConversionView } from '../../api/publisherConversionsApi'
import { useAuth } from '../../auth/useAuth'
import { QueryError } from '../../shared/components/QueryError'
import { conversionStatusLabels, displayLabel, invoiceStatusLabels } from '../../shared/constants/displayLabels'
import type { QueryFilter } from '../../shared/types/api'

const stages: Record<string, string> = { Pending: 'Chờ duyệt', Approved: 'Đã duyệt, chưa vào hóa đơn', Invoiced: 'Đã vào hóa đơn',
  Paid: 'Đã thanh toán', Rejected: 'Đã từ chối', Fraud: 'Gian lận', Cancelled: 'Đã hủy', Refunded: 'Đã hoàn tiền' }
const reasons: Record<string, string> = { pending: 'Đơn hàng đang chờ xét duyệt', approved: 'Đơn hàng đã được duyệt',
  rejected: 'Đơn hàng không được duyệt', fraud: 'Đơn hàng bị đánh dấu gian lận', paid: 'Đã ghi nhận thanh toán', cancelled: 'Đơn hàng đã hủy',
  refunded: 'Đã hoàn tiền toàn bộ', 'partially-refunded': 'Đã hoàn tiền một phần', 'amount-adjusted': 'Giá trị đơn hoặc hoa hồng đã điều chỉnh',
  'legacy-snapshot': 'Trạng thái được ghi nhận khi bắt đầu lưu lịch sử', 'invoice-reserved': 'Đơn hàng được đưa vào hóa đơn',
  'invoice-released': 'Đơn hàng được gỡ khỏi hóa đơn đã hủy', 'invoice-issued': 'Hóa đơn đã phát hành',
  'invoice-paid': 'Hóa đơn đã được ghi nhận thanh toán', 'invoice-cancelled': 'Hóa đơn đã hủy' }
const money = (amount: number, currency: string) => `${new Intl.NumberFormat('vi-VN', { maximumFractionDigits: 2 }).format(amount)} ${currency}`
const date = (value: string) => new Date(value).toLocaleString('vi-VN')

// Dùng read model Publisher để trạng thái thu nhập được giải thích mà không lộ dữ liệu duyệt nội bộ.
export function PublisherConversionsPage() {
  const { currentUser } = useAuth()
  const [search, setSearch] = useState('')
  const [stage, setStage] = useState<string>()
  const [status, setStatus] = useState<string>()
  const [page, setPage] = useState(1)
  const [pageSize, setPageSize] = useState(10)
  const [selectedId, setSelectedId] = useState<string>()
  const filter: QueryFilter = { pageIndex: page, pageSize, search: search.trim() || undefined,
    conditions: [...(stage ? [{ field: 'earningsStage', operator: 'Equal', value: stage }] : []),
      ...(status ? [{ field: 'status', operator: 'Equal', value: status }] : [])],
    sorts: [{ field: 'convertedAt', direction: 'Desc' }, { field: 'id', direction: 'Desc' }] }
  const list = useQuery({ queryKey: ['publisher-conversions', currentUser?.userId, filter], queryFn: () => publisherConversionsApi.search(filter) })
  const detail = useQuery({ queryKey: ['publisher-conversion', currentUser?.userId, selectedId], enabled: Boolean(selectedId), queryFn: () => publisherConversionsApi.getById(selectedId!) })
  const history = useQuery({ queryKey: ['publisher-conversion-history', currentUser?.userId, selectedId], enabled: Boolean(selectedId), queryFn: () => publisherConversionsApi.timeline(selectedId!) })
  const columns: ColumnsType<PublisherConversionView> = [
    { title: 'Đơn hàng', dataIndex: 'orderId' }, { title: 'Chiến dịch', dataIndex: 'campaignName' },
    { title: 'Thời điểm chuyển đổi', dataIndex: 'convertedAt', render: date },
    { title: 'Giá trị đơn', render: (_, row) => money(row.orderAmount, row.currency), align: 'right' },
    { title: 'Hoa hồng', render: (_, row) => money(row.commissionAmount, row.currency), align: 'right' },
    { title: 'Trạng thái đơn', dataIndex: 'status', render: (value: string) => displayLabel(conversionStatusLabels, value) },
    { title: 'Tình trạng hoa hồng', dataIndex: 'earningsStage', render: (value: string) => <Tag>{stages[value] ?? value}</Tag> },
    { title: 'Chi tiết', render: (_, row) => <Space><Button icon={<EyeOutlined />} onClick={() => setSelectedId(row.id)}>Xem lịch sử</Button><Link to={`/disputes?campaignId=${row.campaignId}&conversionId=${row.id}`}>Khiếu nại</Link></Space> },
  ]
  const conversion = detail.data
  return <>
    <div className="dashboard-toolbar"><div><h1 className="page-title">Đơn & hoa hồng</h1><p className="page-subtitle">Theo dõi đơn hàng, hoa hồng và hóa đơn của bạn.</p></div>
      <Button icon={<ReloadOutlined />} loading={list.isFetching} onClick={() => list.refetch()}>Làm mới</Button></div>
    <Alert type="info" showIcon title="Hoa hồng theo từng giai đoạn" description="Mỗi đơn chỉ thuộc một nhóm hoa hồng tại một thời điểm. Hoa hồng chờ duyệt hoặc nằm trong hóa đơn chưa phải khoản tiền có thể rút." />
    <Card className="report-section"><Space wrap>
      <Input.Search aria-label="Tìm mã đơn hàng" placeholder="Tìm mã đơn hàng" value={search} maxLength={120} allowClear onChange={(event) => { setSearch(event.target.value); setPage(1) }} />
      <Select aria-label="Tình trạng hoa hồng" placeholder="Tình trạng hoa hồng" style={{ width: 240 }} value={stage} allowClear options={Object.entries(stages).map(([value, label]) => ({ value, label }))} onChange={(value) => { setStage(value); setPage(1) }} />
      <Select aria-label="Trạng thái đơn" placeholder="Trạng thái đơn" style={{ width: 180 }} value={status} allowClear options={Object.entries(conversionStatusLabels).map(([value, label]) => ({ value, label }))} onChange={(value) => { setStatus(value); setPage(1) }} />
    </Space></Card>
    {list.isError && <QueryError onRetry={() => list.refetch()} />}
    <Card className="report-section"><Table rowKey="id" columns={columns} dataSource={list.data?.items ?? []} loading={list.isFetching} scroll={{ x: 1100 }} locale={{ emptyText: 'Chưa có đơn hàng phù hợp.' }}
      pagination={{ current: page, pageSize, total: list.data?.totalItems ?? 0, showSizeChanger: true, onChange: (nextPage, size) => { setPage(nextPage); setPageSize(size) } }} /></Card>
    <Modal title="Chi tiết đơn hàng và lịch sử" open={Boolean(selectedId)} onCancel={() => setSelectedId(undefined)} footer={null} width={800} destroyOnHidden>
      {detail.isError && <QueryError onRetry={() => detail.refetch()} />}
      {conversion && <Descriptions column={1} bordered size="small" items={[
        { key: 'order', label: 'Mã đơn hàng', children: conversion.orderId }, { key: 'campaign', label: 'Chiến dịch', children: conversion.campaignName },
        { key: 'amount', label: 'Giá trị đơn', children: money(conversion.orderAmount, conversion.currency) }, { key: 'commission', label: 'Hoa hồng', children: money(conversion.commissionAmount, conversion.currency) },
        { key: 'reason', label: 'Thông tin công bố', children: reasons[conversion.publicReasonCode] ?? 'Trạng thái đã cập nhật' },
        { key: 'invoice', label: 'Hóa đơn', children: conversion.invoiceId ? <Space direction="vertical"><Link to={`/invoices?invoiceId=${conversion.invoiceId}`}>{conversion.invoiceId}</Link><span>{displayLabel(invoiceStatusLabels, conversion.invoiceStatus)}</span></Space> : 'Chưa vào hóa đơn' },
      ]} />}
      <Typography.Title level={5}>Lịch sử công bố</Typography.Title>
      {(conversion?.historyIsPartial || history.data?.isPartial) && <Alert type="warning" showIcon title="Lịch sử trước đây chưa đầy đủ" description="Bản ghi cũ chỉ phản ánh trạng thái đã biết, không thể hiện đầy đủ các lần thay đổi trước đó." />}
      {history.data?.isTruncated && <Alert type="info" title="Đang hiển thị 500 thay đổi gần nhất." />}
      {history.isError && <QueryError onRetry={() => history.refetch()} />}
      {history.isLoading ? <Typography.Paragraph>Đang tải lịch sử…</Typography.Paragraph> : <Timeline items={history.data?.items.map((item) => ({ children: <><Typography.Text strong>{reasons[item.publicReasonCode] ?? 'Trạng thái đã cập nhật'}</Typography.Text><div>{date(item.occurredAt)} · {money(item.commissionAmount, item.currency)}</div>{item.invoiceId && <Typography.Text type="secondary">Hóa đơn: {item.invoiceId}</Typography.Text>}</> })) ?? []} />}
      {history.data?.items.length === 0 && <Typography.Paragraph>Chưa có lịch sử công bố.</Typography.Paragraph>}
    </Modal>
  </>
}
