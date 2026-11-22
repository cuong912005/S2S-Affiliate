import { useRef, useState } from 'react'
import { useSearchParams } from 'react-router-dom'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { Alert, App, Button, Card, Drawer, Form, Input, List, Modal, Select, Space, Table, Tag } from 'antd'
import { disputesApi as api, type Dispute } from '../../api/disputesApi'
import { conversionsApi } from '../../api/conversionsApi'
import { useAuth } from '../../auth/useAuth'
import { errorMessage } from '../../shared/utils/errors'

const statuses: Record<string, string> = { Open: 'Mới mở', AwaitingAdvertiser: 'Chờ nhà quảng cáo', Escalated: 'Đã chuyển cấp', Resolved: 'Đã kết luận', Withdrawn: 'Đã rút' }
const application: Record<string, string> = { Applied: 'Đã áp dụng: trở về chờ duyệt', PendingManualAction: 'Cần xử lý thủ công về tài chính', NoChange: 'Giữ nguyên chuyển đổi' }
// Giữ phiên bản và khóa theo nội dung quyết định để retry không gửi thêm phản hồi hoặc áp lệnh lần nữa.
export function DisputesPage() {
  const [params] = useSearchParams()
  const { hasAnyPermission, currentUser } = useAuth()
  const admin = currentUser?.role === 'Admin'
  const { message } = App.useApp()
  const cache = useQueryClient()
  const [selected, setSelected] = useState<string | undefined>(params.get('disputeId') ?? undefined)
  const [status, setStatus] = useState<string>()
  const [page, setPage] = useState(1)
  const [creating, setCreating] = useState(Boolean(currentUser?.role === 'Publisher' && params.get('campaignId') && params.get('conversionId')))
  const [body, setBody] = useState('')
  const [visibility, setVisibility] = useState('Public')
  const [resolution, setResolution] = useState('Uphold')
  const [assignee, setAssignee] = useState('')
  const [form] = Form.useForm()
  const keys = useRef(new Map<string, string>())
  const key = (value: unknown) => { const hash = JSON.stringify(value); let id = keys.current.get(hash); if (!id) { id = crypto.randomUUID(); keys.current.set(hash, id) } return id }
  const list = useQuery({ queryKey: ['disputes', status, params.get('conversionId'), page], queryFn: () => api.search(status, params.get('conversionId') ?? undefined, page) })
  const detail = useQuery({ queryKey: ['dispute', selected], queryFn: () => api.get(selected!), enabled: Boolean(selected) })
  const c = detail.data?.case
  const conversion = useQuery({ queryKey: ['dispute-conversion', c?.conversionId], queryFn: () => conversionsApi.getById(c!.conversionId!), enabled: Boolean(admin && c?.conversionId) })
  const active = c && !['Resolved', 'Withdrawn'].includes(c.status)
  const update = useMutation({ mutationFn: async (work: () => Promise<unknown>) => work(), onSuccess: async () => { setBody(''); keys.current.clear(); await Promise.all([cache.invalidateQueries({ queryKey: ['disputes'] }), cache.invalidateQueries({ queryKey: ['dispute'] }), cache.invalidateQueries({ queryKey: ['publisher-conversions'] }), cache.invalidateQueries({ queryKey: ['dispute-conversion'] })]); message.success('Đã lưu.') }, onError: e => message.error(errorMessage(e, 'Không lưu được. Nếu dữ liệu đã thay đổi, tải lại và xem xét trước khi thử lại.')) })
  const act = (action: 'assign' | 'resolve' | 'withdraw' | 'escalate') => {
    if (!c) return
    if (action === 'resolve' && !body.trim()) { message.error('Nhập nội dung kết luận.'); return }
    const request = { rowVersion: c.rowVersion, message: body || undefined, resolution: action === 'resolve' ? resolution : undefined, expectedConversionVersion: action === 'resolve' ? conversion.data?.rowVersion : undefined, assigneeId: action === 'assign' ? assignee : undefined }
    update.mutate(() => api.act(c.id, action, { ...request, idempotencyKey: key({ id: c.id, action, ...request }) }))
  }
  const create = async () => {
    const values = await form.validateFields()
    update.mutate(async () => { const result = await api.create({ ...values, conversionId: values.conversionId || undefined, idempotencyKey: key(values) }); setCreating(false); form.resetFields(); setSelected(result.id) })
  }
  const download = async (id: string, name: string) => {
    try { const blob = await api.download(c!.id, id); const url = URL.createObjectURL(blob); const a = document.createElement('a'); a.href = url; a.download = name; a.click(); URL.revokeObjectURL(url) } catch (e) { message.error(errorMessage(e, 'Không tải được chứng cứ.')) }
  }
  return <Card title="Khiếu nại" extra={<Space><Button onClick={() => list.refetch()}>Tải lại</Button>{hasAnyPermission(['disputes.create']) && <Button type="primary" onClick={() => setCreating(true)}>Gửi khiếu nại</Button>}</Space>}>
    <Alert type="info" title="Đơn chưa vào hóa đơn được giữ khỏi xét thanh toán khi vụ việc đang mở. Kết luận và tình trạng áp dụng được theo dõi riêng." />
    <Select aria-label="Lọc trạng thái khiếu nại" allowClear placeholder="Tất cả trạng thái" value={status} onChange={value => { setStatus(value); setPage(1) }} options={Object.entries(statuses).map(([value, label]) => ({ value, label }))} style={{ width: 230, margin: '16px 0' }} />
    {list.isError && <Alert type="error" title="Không tải được danh sách khiếu nại." />}
    <Table<Dispute> rowKey="id" dataSource={list.data ?? []} loading={list.isFetching} pagination={false} columns={[
      { title: 'Đơn hàng', render: (_, row) => <Button type="link" onClick={() => setSelected(row.id)}>{row.orderReference || 'Không có mã đơn'}</Button> },
      { title: 'Lý do', dataIndex: 'reason' }, { title: 'Trạng thái', render: (_, row) => statuses[row.status] ?? row.status },
      { title: 'Hạn phản hồi', render: (_, row) => new Date(row.responseDueAt).toLocaleString('vi-VN') },
      { title: 'Áp dụng', render: (_, row) => application[row.resolutionApplicationStatus ?? ''] ?? (row.holdActive ? 'Đang giữ xét thanh toán' : 'Đang điều tra') },
    ]} />
    <Space style={{ marginTop: 16 }}><Button disabled={page === 1 || list.isFetching} onClick={() => setPage(page - 1)}>Trang trước</Button><span>Trang {page}</span><Button disabled={(list.data?.length ?? 0) < 30 || list.isFetching} onClick={() => setPage(page + 1)}>Trang sau</Button></Space>
    <Modal title="Gửi khiếu nại" open={creating} onCancel={() => setCreating(false)} onOk={() => void create()} confirmLoading={update.isPending}>
      <Form form={form} layout="vertical" initialValues={{ campaignId: params.get('campaignId') ?? '', conversionId: params.get('conversionId') ?? '' }}>
        <Form.Item name="campaignId" label="Mã chiến dịch" rules={[{ required: true }, { type: 'string', pattern: /^[0-9a-f-]{36}$/i, message: 'Mã chiến dịch không hợp lệ.' }]}><Input /></Form.Item>
        <Form.Item name="conversionId" label="Mã chuyển đổi (bỏ trống nếu thiếu đơn)"><Input /></Form.Item>
        <Form.Item name="orderReference" label="Mã đơn hàng (bắt buộc nếu thiếu đơn)"><Input maxLength={120} /></Form.Item>
        <Form.Item name="reason" label="Lý do" rules={[{ required: true }]}><Input maxLength={80} /></Form.Item>
        <Form.Item name="message" label="Nội dung khiếu nại" rules={[{ required: true }]}><Input.TextArea maxLength={4000} /></Form.Item>
      </Form>
    </Modal>
    <Drawer title="Chi tiết khiếu nại" open={Boolean(selected)} onClose={() => setSelected(undefined)} size="large">
      {detail.isError && <Alert type="error" title="Không tải được vụ việc." action={<Button onClick={() => detail.refetch()}>Thử lại</Button>} />}
      {c && <Space orientation="vertical" style={{ width: '100%' }}>
        <Tag>{statuses[c.status]}</Tag><strong>{c.orderReference} — {c.reason}</strong>
        {c.resolutionApplicationStatus && <Alert type={c.resolutionApplicationStatus === 'PendingManualAction' ? 'warning' : 'info'} title={application[c.resolutionApplicationStatus] ?? c.resolutionApplicationStatus} />}
        <List header="Trao đổi" dataSource={detail.data?.messages} renderItem={m => <List.Item><div>{m.visibility === 'Internal' && <Tag color="orange">Nội bộ</Tag>}{m.body}<div><small>{new Date(m.createdAt).toLocaleString('vi-VN')}</small></div></div></List.Item>} />
        <List header="Chứng cứ" dataSource={detail.data?.attachments} renderItem={a => <List.Item><Button onClick={() => void download(a.id, a.fileName)}>{a.fileName}{a.visibility === 'Internal' ? ' (Nội bộ)' : ''}</Button></List.Item>} />
        <Button onClick={() => { void detail.refetch(); void conversion.refetch() }}>Tải dữ liệu mới nhất</Button>
        {active && hasAnyPermission(['disputes.respond']) && <>
          <Input.TextArea aria-label="Phản hồi vụ việc" value={body} onChange={e => setBody(e.target.value)} maxLength={4000} />
          {admin && <Select aria-label="Phạm vi phản hồi" value={visibility} onChange={setVisibility} options={[{ value: 'Public', label: 'Công khai cho các bên' }, { value: 'Internal', label: 'Nội bộ Admin' }]} />}
          <Button loading={update.isPending} disabled={!body.trim()} onClick={() => { const request = { rowVersion: c.rowVersion, body, visibility }; update.mutate(() => api.message(c.id, { ...request, idempotencyKey: key({ id: c.id, ...request }) })) }}>Gửi phản hồi</Button>
          <label>Chứng cứ PDF/PNG/JPEG/TXT, tối đa 5 MiB<input aria-label="Tải chứng cứ" type="file" accept=".pdf,.png,.jpg,.jpeg,.txt" disabled={update.isPending} onChange={e => { const file = e.target.files?.[0]; if (file) { if (file.size > 5242880) message.error('Tệp vượt 5 MiB.'); else update.mutate(() => api.upload(c.id, file, c.rowVersion, visibility)) } e.target.value = '' }} /></label>
          <Space><Button disabled={update.isPending} onClick={() => act('escalate')}>Chuyển cấp</Button>{currentUser?.role === 'Publisher' && <Button disabled={update.isPending} onClick={() => act('withdraw')}>Rút khiếu nại</Button>}</Space>
          {hasAnyPermission(['disputes.assign']) && <Space><Input aria-label="Mã Admin nhận xử lý" value={assignee} onChange={e => setAssignee(e.target.value)} /><Button disabled={!assignee || update.isPending} onClick={() => act('assign')}>Phân công</Button></Space>}
          {hasAnyPermission(['disputes.resolve']) && <Space wrap><Select aria-label="Kết luận" value={resolution} onChange={setResolution} options={[{ value: 'Uphold', label: 'Giữ nguyên quyết định' }, { value: 'Reopen', label: 'Phục hồi về chờ duyệt' }, { value: 'ManualAction', label: 'Cần xử lý tài chính thủ công' }]} /><Button disabled={update.isPending || !body.trim() || (resolution === 'Reopen' && Boolean(c.conversionId) && !conversion.data?.rowVersion)} onClick={() => act('resolve')}>Lưu kết luận</Button></Space>}
        </>}
      </Space>}
    </Drawer>
  </Card>
}
