import { useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { Alert, App, Button, Input, InputNumber, Modal, Select, Space, Table, Tag } from 'antd'
import type { ColumnsType } from 'antd/es/table'
import type { ReconciliationItemDetailView } from '../../api/reconciliationsApi'
import { reconciliationResolutionsApi as api, type ResolutionAction, type ResolutionLine, type ResolutionResult } from '../../api/reconciliationResolutionsApi'
import { useAuth } from '../../auth/useAuth'
import { displayLabel, conversionStatusLabels, matchStatusLabels } from '../../shared/constants/displayLabels'
import { errorMessage } from '../../shared/utils/errors'

const labels: Record<ResolutionAction, string> = { ApproveMatched: 'Duyệt dòng khớp', AdjustMismatch: 'Điều chỉnh số tiền', Ignore: 'Bỏ qua', RequestInvestigation: 'Yêu cầu điều tra' }
const statusLabels = { Applied: 'Đã áp dụng', Conflict: 'Cần đối chiếu lại', Rejected: 'Không áp dụng' }
const amount = (value?: number, currency?: string) => value == null ? '–' : `${new Intl.NumberFormat('vi-VN').format(value)} ${currency ?? ''}`

export function ReconciliationResolutionPanel({ sessionId, items, onReload }: { sessionId: string; items: ReconciliationItemDetailView[]; onReload: () => void }) {
  const { hasAnyPermission } = useAuth()
  const { message } = App.useApp()
  const cache = useQueryClient()
  const [selected, setSelected] = useState<React.Key[]>([])
  const [action, setAction] = useState<ResolutionAction>('ApproveMatched')
  const [reason, setReason] = useState('')
  const [saleAmount, setSaleAmount] = useState<number | null>(null)
  const [commissionAmount, setCommissionAmount] = useState<number | null>(null)
  const [staged, setStaged] = useState<ResolutionLine[]>()
  const [results, setResults] = useState<ResolutionResult[]>()
  const [historyPage, setHistoryPage] = useState(1)
  const canResolve = hasAnyPermission(['reconciliations.resolve'])
  const history = useQuery({ queryKey: ['reconciliation-resolutions', sessionId, historyPage], queryFn: () => api.search(sessionId, { pageIndex: historyPage, pageSize: 10 }) })
  const submit = useMutation({
    mutationFn: () => api.apply(sessionId, staged!),
    onSuccess: async data => {
      setResults(data)
      setSelected([])
      if (data.every(x => x.status === 'Applied')) message.success('Đã lưu các quyết định đối soát.')
      else message.warning('Một số dòng cần kiểm tra lại. Xem kết quả từng dòng.')
      await Promise.all([cache.invalidateQueries({ queryKey: ['reconciliation-resolutions', sessionId] }), cache.invalidateQueries({ queryKey: ['conversions'] }), cache.invalidateQueries({ queryKey: ['publisher-conversions'] })])
    },
    onError: error => message.error(errorMessage(error, 'Chưa nhận được kết quả. Thử lại để tiếp tục cùng quyết định.')),
  })
  // Chỉ cho điều chỉnh tiền khi hai bên cùng tiền tệ và có phiên bản đơn tại thời điểm so sánh.
  const eligible = (row: ReconciliationItemDetailView) => {
    if (action === 'ApproveMatched') return row.outcome === 'Matched' && Boolean(row.systemRowVersion && row.conversionId) && hasAnyPermission(['conversions.approve'])
    if (action === 'AdjustMismatch') return ['AmountMismatch', 'MultipleDifferences'].includes(row.outcome) && Boolean(row.systemRowVersion && row.conversionId) && row.systemCurrency === row.uploadedCurrency && hasAnyPermission(['conversions.adjust'])
    return true
  }
  // Chốt nội dung và khóa từng dòng ở bước xem trước để lần retry không đổi quyết định đã xác nhận.
  const preview = () => {
    const rows = items.filter(row => selected.includes(row.id))
    if (!rows.length || rows.length > 100 || rows.some(row => !eligible(row))) { message.error('Chọn tối đa 100 dòng phù hợp với thao tác.'); return }
    if (action !== 'ApproveMatched' && !reason.trim()) { message.error('Nhập lý do trước khi tiếp tục.'); return }
    if (action === 'AdjustMismatch' && saleAmount == null && commissionAmount == null) { message.error('Nhập giá trị đơn hàng hoặc hoa hồng đích.'); return }
    setResults(undefined)
    setStaged(rows.map(row => ({ itemId: row.id, action, idempotencyKey: crypto.randomUUID(), expectedConversionVersion: row.systemRowVersion, reason: reason.trim() || undefined, saleAmount: action === 'AdjustMismatch' ? saleAmount ?? undefined : undefined, commissionAmount: action === 'AdjustMismatch' ? commissionAmount ?? undefined : undefined })))
    submit.reset()
  }
  const columns: ColumnsType<ReconciliationItemDetailView> = [
    { title: 'Đơn hàng', dataIndex: 'orderId' },
    { title: 'So sánh', render: (_, row) => displayLabel(matchStatusLabels, row.outcome) },
    { title: 'Trước: đơn hàng', render: (_, row) => amount(row.systemAmount, row.systemCurrency) },
    { title: 'Trong tệp', render: (_, row) => amount(row.uploadedAmount, row.uploadedCurrency) },
    { title: 'Trạng thái', render: (_, row) => displayLabel(conversionStatusLabels, row.systemStatus) },
    { title: 'Phiên đối soát', render: (_, row) => row.systemRowVersion ? 'Có dữ liệu đối chiếu' : 'Lịch sử: cần đối soát mới' },
  ]
  const resultColumns: ColumnsType<ResolutionResult> = [
    { title: 'Đơn hàng', render: (_, row) => items.find(x => x.id === row.itemId)?.orderId ?? row.itemId },
    { title: 'Quyết định', render: (_, row) => labels[row.action] },
    { title: 'Kết quả', render: (_, row) => <Tag color={row.status === 'Applied' ? 'green' : row.status === 'Conflict' ? 'orange' : 'red'}>{statusLabels[row.status]}{row.replayed ? ' (đã lưu)' : ''}</Tag> },
    { title: 'Đơn hàng trước → sau', render: (_, row) => `${amount(row.before?.orderAmount, row.before?.currency)} → ${amount(row.after?.orderAmount, row.after?.currency)}` },
    { title: 'Hoa hồng trước → sau', render: (_, row) => `${amount(row.before?.commissionAmount, row.before?.currency)} → ${amount(row.after?.commissionAmount, row.after?.currency)}` },
    { title: 'Chi tiết', render: (_, row) => row.errorMessage ?? 'Đã lưu quyết định.' },
  ]
  return <div style={{ marginTop: 24 }}>
    <h3>Quyết định đối soát</h3>
    <Alert type="info" message="Kết quả so sánh được giữ nguyên. Quyết định chỉ thay đổi chuyển đổi khi dữ liệu vẫn khớp và chưa thuộc hóa đơn." />
    {canResolve && <>
      <Space wrap style={{ margin: '16px 0' }}>
        <Select aria-label="Thao tác đối soát" value={action} style={{ width: 220 }} options={(Object.keys(labels) as ResolutionAction[]).filter(x => x === 'ApproveMatched' ? hasAnyPermission(['conversions.approve']) : x === 'AdjustMismatch' ? hasAnyPermission(['conversions.adjust']) : true).map(value => ({ value, label: labels[value] }))} onChange={value => { setAction(value); setSelected([]) }} />
        <Input aria-label="Lý do quyết định" placeholder="Lý do quyết định" maxLength={500} value={reason} onChange={event => setReason(event.target.value)} style={{ width: 280 }} />
        {action === 'AdjustMismatch' && <><InputNumber aria-label="Giá trị đơn hàng đích" placeholder="Giá trị đơn hàng đích" min={0.01} precision={2} value={saleAmount} onChange={setSaleAmount} /><InputNumber aria-label="Hoa hồng đích" placeholder="Hoa hồng đích" min={0} precision={2} value={commissionAmount} onChange={setCommissionAmount} /></>}
        <Button type="primary" disabled={!selected.length} onClick={preview}>Xem trước {selected.length} dòng</Button>
      </Space>
      <Table size="small" rowKey="id" columns={columns} dataSource={items} rowSelection={{ selectedRowKeys: selected, onChange: setSelected, getCheckboxProps: row => ({ disabled: !eligible(row) }) }} pagination={{ pageSize: 10 }} scroll={{ x: 900 }} />
    </>}
    <h4>Lịch sử quyết định</h4>
    {history.isError && <Alert type="error" message="Không tải được lịch sử quyết định." action={<Button onClick={() => history.refetch()}>Thử lại</Button>} />}
    <Table rowKey="id" size="small" columns={resultColumns} dataSource={history.data?.items ?? []} loading={history.isLoading} pagination={{ current: historyPage, pageSize: 10, total: history.data?.totalItems ?? 0, onChange: setHistoryPage }} scroll={{ x: 1000 }} />
    <Modal title="Xác nhận quyết định đối soát" open={Boolean(staged)} width={1050} onCancel={() => { if (!submit.isPending) setStaged(undefined) }} footer={results ? <Button onClick={() => { setStaged(undefined); onReload() }}>Đóng và tải lại</Button> : <Space><Button disabled={submit.isPending} onClick={() => setStaged(undefined)}>Quay lại</Button><Button type="primary" loading={submit.isPending} onClick={() => submit.mutate()}>{submit.isError ? 'Thử lại cùng quyết định' : 'Áp dụng quyết định'}</Button></Space>}>
      {results ? <><Table rowKey="id" columns={resultColumns} dataSource={results} pagination={false} scroll={{ x: 950 }} />{results.some(x => x.status === 'Conflict') && <Alert type="warning" message="Dòng xung đột cần xem lại chuyển đổi và tạo phiên đối soát mới; các dòng đã thành công được giữ nguyên." />}</> : <>
        <Alert type="warning" message={`${staged?.length ?? 0} dòng sẽ được xử lý từng dòng. ${staged?.[0] ? labels[staged[0].action] : ''}`} description={staged?.[0]?.reason || 'Không ghi thêm lý do.'} />
        <Table size="small" rowKey="itemId" dataSource={staged} pagination={false} columns={[
          { title: 'Đơn hàng', render: (_, row) => items.find(x => x.id === row.itemId)?.orderId },
          { title: 'Giá trị hiện tại trong kết quả', render: (_, row) => { const item = items.find(x => x.id === row.itemId); return amount(item?.systemAmount, item?.systemCurrency) } },
          { title: 'Sau quyết định: đơn hàng', render: (_, row) => row.action === 'AdjustMismatch' && row.saleAmount != null ? amount(row.saleAmount, items.find(x => x.id === row.itemId)?.systemCurrency) : 'Giữ nguyên' },
          { title: 'Sau quyết định: hoa hồng', render: (_, row) => row.commissionAmount != null ? amount(row.commissionAmount, items.find(x => x.id === row.itemId)?.systemCurrency) : 'Giữ nguyên' },
          { title: 'Sau quyết định: trạng thái', render: (_, row) => row.action === 'ApproveMatched' ? 'Đã duyệt' : 'Giữ nguyên' },
        ]} />
      </>}
    </Modal>
  </div>
}
