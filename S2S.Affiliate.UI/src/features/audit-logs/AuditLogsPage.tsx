import { EyeOutlined, ReloadOutlined } from '@ant-design/icons'
import { useQuery } from '@tanstack/react-query'
import { Alert, Button, Card, Descriptions, Input, Modal, Space, Table, Typography } from 'antd'
import type { ColumnsType } from 'antd/es/table'
import dayjs from 'dayjs'
import { useState } from 'react'

import { auditLogsApi, type AuditLogView } from '../../api/auditLogsApi'
import { useAuth } from '../../auth/useAuth'
import { QueryError } from '../../shared/components/QueryError'
import { ReportDateRange, type DateRange } from '../../shared/components/ReportDateRange'
import type { QueryFilter } from '../../shared/types/api'

// Dùng cận ngày kết thúc loại trừ để bao trọn ngày người dùng chọn khi lọc audit.
export function AuditLogsPage() {
  const { currentUser } = useAuth()
  const [dateRange, setDateRange] = useState<DateRange>([dayjs().subtract(29, 'day'), dayjs()])
  const [search, setSearch] = useState('')
  const [action, setAction] = useState('')
  const [actor, setActor] = useState('')
  const [page, setPage] = useState(1)
  const [pageSize, setPageSize] = useState(10)
  const [selectedId, setSelectedId] = useState<string>()
  const validActor = !actor || /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i.test(actor)
  const filter: QueryFilter = { pageIndex: page, pageSize, search: search.trim() || undefined, conditions: [
    { field: 'createdAt', operator: 'GreaterThanOrEqual', value: dateRange[0].startOf('day').toISOString() },
    { field: 'createdAt', operator: 'LessThan', value: dateRange[1].add(1, 'day').startOf('day').toISOString() },
    ...(action.trim() ? [{ field: 'action', operator: 'Equal', value: action.trim() }] : []),
    ...(actor && validActor ? [{ field: 'actorId', operator: 'Equal', value: actor }] : []),
  ], sorts: [{ field: 'createdAt', direction: 'Desc' }, { field: 'id', direction: 'Desc' }] }
  const logs = useQuery({ queryKey: ['audit-logs', currentUser?.userId, filter], queryFn: () => auditLogsApi.search(filter), enabled: validActor })
  const detail = useQuery({ queryKey: ['audit-log', currentUser?.userId, selectedId], queryFn: () => auditLogsApi.getById(selectedId!), enabled: Boolean(selectedId) })
  const columns: ColumnsType<AuditLogView> = [
    { title: 'Thời điểm', dataIndex: 'createdAt', render: (value: string) => new Date(value).toLocaleString('vi-VN') },
    { title: 'Người thao tác', dataIndex: 'actorId', render: (value: string | null, row) => <Space direction="vertical" size={0}><span>{value ?? 'Hệ thống'}</span><Typography.Text type="secondary">{row.actorRole}</Typography.Text></Space> },
    { title: 'Thao tác', dataIndex: 'action' }, { title: 'Loại đối tượng', dataIndex: 'objectType' },
    { title: 'Mã đối tượng', dataIndex: 'objectId', ellipsis: true }, { title: 'Mã liên kết', dataIndex: 'correlationId', ellipsis: true },
    { title: 'Chi tiết', render: (_, row) => <Button icon={<EyeOutlined />} onClick={() => setSelectedId(row.id)}>Xem thay đổi</Button> },
  ]

  return <>
    <div className="dashboard-toolbar">
      <div><h1 className="page-title">Nhật ký thao tác</h1><p className="page-subtitle">Tra cứu các lần thay đổi dữ liệu theo người thực hiện, đối tượng và thời điểm.</p></div>
      <Space wrap><ReportDateRange value={dateRange} onChange={(range) => { setDateRange(range); setPage(1) }} /><Button icon={<ReloadOutlined />} disabled={!validActor} loading={logs.isFetching} onClick={() => logs.refetch()}>Làm mới</Button></Space>
    </div>
    <Card className="report-section"><Space wrap>
      <Input.Search aria-label="Tìm mã đối tượng" placeholder="Mã đối tượng" value={search} maxLength={120} allowClear onChange={(event) => { setSearch(event.target.value); setPage(1) }} />
      <Input aria-label="Lọc thao tác" placeholder="Thao tác (ví dụ approve)" value={action} maxLength={100} allowClear onChange={(event) => { setAction(event.target.value); setPage(1) }} />
      <Input aria-label="Mã người thao tác" placeholder="Mã người thao tác" value={actor} maxLength={36} allowClear status={validActor ? undefined : 'error'} onChange={(event) => { setActor(event.target.value); setPage(1) }} />
    </Space>{!validActor && <Typography.Paragraph type="danger">Mã người thao tác phải có định dạng UUID.</Typography.Paragraph>}</Card>
    {logs.isError && <QueryError onRetry={() => logs.refetch()} />}
    <Card className="report-section"><Table rowKey="id" columns={columns} dataSource={validActor ? logs.data?.items ?? [] : []} loading={logs.isFetching}
      scroll={{ x: 1200 }} locale={{ emptyText: 'Không có nhật ký phù hợp.' }} pagination={{ current: page, pageSize, total: validActor ? logs.data?.totalItems ?? 0 : 0, showSizeChanger: true,
        onChange: (nextPage, size) => { setPage(nextPage); setPageSize(size) } }} /></Card>
    <Modal title="Chi tiết nhật ký" open={Boolean(selectedId)} onCancel={() => setSelectedId(undefined)} footer={null} width={850} destroyOnHidden>
      <Alert type="info" showIcon title="Dữ liệu trước/sau đã được lọc" description="Chỉ hiển thị trường định danh, trạng thái và giá trị nghiệp vụ được phép công bố. Nội dung tự do và thông tin nhạy cảm được ẩn." />
      {detail.isError && <QueryError onRetry={() => detail.refetch()} />}
      {detail.isLoading && <Typography.Paragraph>Đang tải chi tiết…</Typography.Paragraph>}
      {detail.data && <><Descriptions column={1} size="small" items={[
        { key: 'actor', label: 'Người thao tác', children: detail.data.log.actorId ?? 'Hệ thống' }, { key: 'action', label: 'Thao tác', children: detail.data.log.action },
        { key: 'object', label: 'Đối tượng', children: `${detail.data.log.objectType} · ${detail.data.log.objectId}` }, { key: 'correlation', label: 'Mã liên kết', children: detail.data.log.correlationId ?? '—' },
      ]} /><Typography.Title level={5}>Trước thay đổi</Typography.Title><pre style={{ whiteSpace: 'pre-wrap', overflowWrap: 'anywhere' }}>{JSON.stringify(detail.data.before, null, 2)}</pre>
        <Typography.Title level={5}>Sau thay đổi</Typography.Title><pre style={{ whiteSpace: 'pre-wrap', overflowWrap: 'anywhere' }}>{JSON.stringify(detail.data.after, null, 2)}</pre></>}
    </Modal>
  </>
}
