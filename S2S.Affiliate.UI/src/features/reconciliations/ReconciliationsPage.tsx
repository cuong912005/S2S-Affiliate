import { errorMessage } from '../../shared/utils/errors'
import { DownloadOutlined, EyeOutlined, PlusOutlined, ReloadOutlined, SearchOutlined, UploadOutlined } from '@ant-design/icons'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { Alert, App, Button, Card, DatePicker, Descriptions, Form, Input, Modal, Progress, Select, Space, Statistic, Table, Tag, Upload } from 'antd'
import type { ColumnsType, TablePaginationConfig } from 'antd/es/table'
import dayjs, { type Dayjs } from 'dayjs'
import { useMemo, useState } from 'react'

import { campaignsApi } from '../../api/campaignsApi'
import { reconciliationsApi, type AsyncTaskStatus, type ReconciliationImportRowView, type ReconciliationItemDetailView, type ReconciliationStage, type ReconciliationView } from '../../api/reconciliationsApi'
import { PermissionGuard } from '../../auth/PermissionGuard'
import type { QueryFilter } from '../../shared/types/api'
import { conversionStatusLabels, displayLabel, matchStatusLabels, reconciliationReasons, taskStatusLabels, validationStatusLabels } from '../../shared/constants/displayLabels'
import { QueryError } from '../../shared/components/QueryError'
import { ReconciliationResolutionPanel } from './ReconciliationResolutionPanel'
import { exportFormatOptions, type ExportFormat } from '../../shared/utils/exportFile'

type WizardValues = { campaignId: string; profileId?: string; dateRange: [Dayjs, Dayjs] }
const terminalStages: ReconciliationStage[] = ['Validated', 'Completed', 'Failed', 'Cancelled']
const stageLabels: Record<ReconciliationStage, string> = { UploadPending: 'Chờ tải tệp', Uploaded: 'Đã tải tệp', ReadQueued: 'Chờ đọc', Reading: 'Đang đọc', Validating: 'Đang kiểm tra', Validated: 'Đã kiểm tra', CompareQueued: 'Chờ đối soát', ExportQueued: 'Đang chờ xuất tệp', Exporting: 'Đang xuất tệp', Comparing: 'Đang đối soát', Completed: 'Hoàn thành', Failed: 'Thất bại', Cancelled: 'Đã hủy' }
const statusColors: Record<AsyncTaskStatus, string> = { Pending: 'orange', Running: 'blue', Completed: 'green', Failed: 'red', Cancelled: 'default' }
const money = new Intl.NumberFormat('vi-VN')

// Theo dõi từng giai đoạn đọc, so sánh và xuất để chỉ bật bước tiếp theo khi dữ liệu đã sẵn sàng.
export function ReconciliationsPage() {
  const [form] = Form.useForm<WizardValues>()
  const { message } = App.useApp()
  const queryClient = useQueryClient()
  const [pageIndex, setPageIndex] = useState(1)
  const [pageSize, setPageSize] = useState(10)
  const [search, setSearch] = useState('')
  const [campaignId, setCampaignId] = useState<string>()
  const [wizardOpen, setWizardOpen] = useState(false)
  const [file, setFile] = useState<File>()
  const [uploadProgress, setUploadProgress] = useState(0)
  const [activeId, setActiveId] = useState<string>()
  const [detailId, setDetailId] = useState<string>()
  const [exportFormat, setExportFormat] = useState<ExportFormat>('xlsx')

  const filter = useMemo<QueryFilter>(() => ({ pageIndex, pageSize, search: search.trim() || undefined, conditions: campaignId ? [{ field: 'campaignId', operator: 'Equal', value: campaignId }] : [], sorts: [{ field: 'createdAt', direction: 'Desc' }] }), [campaignId, pageIndex, pageSize, search])
  const listQuery = useQuery({ queryKey: ['reconciliations', filter], queryFn: () => reconciliationsApi.search(filter) })
  const campaignsQuery = useQuery({ queryKey: ['campaign-options-all'], queryFn: () => campaignsApi.search({ pageIndex: 1, pageSize: 100, sorts: [{ field: 'name', direction: 'Asc' }] }) })
  const profilesQuery = useQuery({ queryKey: ['reconciliation-profiles'], queryFn: () => reconciliationsApi.profiles() })
  const campaignOptions = campaignsQuery.data?.items.map((x) => ({ label: `${x.name} (${x.campaignCode})`, value: x.id })) ?? []

  const statusQuery = useQuery({
    queryKey: ['reconciliation-status', activeId], queryFn: () => reconciliationsApi.status(activeId!), enabled: Boolean(activeId),
    refetchInterval: (query) => query.state.data && terminalStages.includes(query.state.data.stage) ? false : 2_000,
  })
  const previewQuery = useQuery({ queryKey: ['reconciliation-preview', activeId], queryFn: () => reconciliationsApi.preview(activeId!, { pageIndex: 1, pageSize: 100 }), enabled: Boolean(activeId && statusQuery.data?.stage === 'Validated') })
  const detailStatusQuery = useQuery({ queryKey: ['reconciliation-status', detailId], queryFn: () => reconciliationsApi.status(detailId!), enabled: Boolean(detailId), refetchInterval: (query) => query.state.data && ['Completed', 'Failed', 'Cancelled'].includes(query.state.data.stage) ? false : 2_000 })
  const resultQuery = useQuery({ queryKey: ['reconciliation-result', detailId], queryFn: () => reconciliationsApi.result(detailId!), enabled: Boolean(detailId && detailStatusQuery.data?.stage === 'Completed') })
  const itemsQuery = useQuery({ queryKey: ['reconciliation-items', detailId], queryFn: () => reconciliationsApi.items(detailId!, { pageIndex: 1, pageSize: 100 }), enabled: Boolean(detailId && detailStatusQuery.data?.stage === 'Completed') })

  const startMutation = useMutation({
    mutationFn: async (values: WizardValues) => {
      if (!file) throw new Error('Chọn tệp .xlsx trước khi tiếp tục.')
      const prepared = await reconciliationsApi.prepareUpload({ campaignId: values.campaignId, profileId: values.profileId, fromDate: values.dateRange[0].format('YYYY-MM-DD'), toDate: values.dateRange[1].format('YYYY-MM-DD'), fileName: file.name, fileSize: file.size })
      setActiveId(prepared.reconciliationId)
      await reconciliationsApi.uploadFile(prepared.reconciliationId, file, setUploadProgress)
      await reconciliationsApi.completeUpload(prepared.reconciliationId)
      await reconciliationsApi.read(prepared.reconciliationId)
      return prepared.reconciliationId
    },
    onSuccess: async () => { message.success('Tệp đã được tiếp nhận và đang được kiểm tra.'); await queryClient.invalidateQueries({ queryKey: ['reconciliations'] }) },
    onError: (error) => message.error(errorMessage(error, 'Không thể tạo phiên đối soát.')),
  })
  const compareMutation = useMutation({ mutationFn: () => reconciliationsApi.compare(activeId!), onSuccess: () => { message.success('Đã xếp hàng đối soát.'); statusQuery.refetch() }, onError: (error) => message.error(errorMessage(error, 'Không thể bắt đầu đối soát.')) })
  const retryMutation = useMutation({ mutationFn: (id: string) => reconciliationsApi.retry(id), onSuccess: () => { message.success('Đã xếp hàng xử lý lại.'); queryClient.invalidateQueries({ queryKey: ['reconciliations'] }); detailStatusQuery.refetch() } })
  const cancelMutation = useMutation({ mutationFn: (id: string) => reconciliationsApi.cancel(id), onSuccess: () => { message.success('Đã hủy phiên đối soát.'); queryClient.invalidateQueries({ queryKey: ['reconciliations'] }); detailStatusQuery.refetch() } })
  const downloadMutation = useMutation({
    mutationFn: ({ id, format }: { id: string; format: ExportFormat }) => reconciliationsApi.downloadResult(id, format),
    onError: (error) => message.error(errorMessage(error, 'Không thể xuất kết quả đối soát. Vui lòng thử lại.')),
  })

  const columns: ColumnsType<ReconciliationView> = [
    { title: 'Mã phiên', dataIndex: 'id', ellipsis: true },
    { title: 'Kỳ đối soát', render: (_, row) => `${dayjs(row.fromDate).format('DD/MM/YYYY')} – ${dayjs(row.toDate).format('DD/MM/YYYY')}`, width: 230 },
    { title: 'Giai đoạn', dataIndex: 'stage', width: 150, render: (stage: ReconciliationStage) => <Tag color={stage === 'Completed' ? 'green' : stage === 'Failed' ? 'red' : 'blue'}>{stageLabels[stage]}</Tag> },
    { title: 'Trạng thái', dataIndex: 'status', width: 140, render: (status: AsyncTaskStatus) => <Tag color={statusColors[status]}>{displayLabel(taskStatusLabels, status)}</Tag> },
    { title: 'Tổng', dataIndex: 'totalRows', align: 'right', width: 80 },
    { title: 'Khớp', dataIndex: 'matchedRows', align: 'right', width: 80 },
    { title: 'Lệch', dataIndex: 'mismatchedRows', align: 'right', width: 80 },
    { title: 'Thao tác', width: 110, render: (_, row) => <Button icon={<EyeOutlined />} onClick={() => setDetailId(row.id)}>Chi tiết</Button> },
  ]
  const previewColumns: ColumnsType<ReconciliationImportRowView> = [
    { title: 'Dòng', dataIndex: 'rowNumber', width: 70 }, { title: 'Mã đơn hàng', dataIndex: 'orderId' }, { title: 'Trạng thái', dataIndex: 'status', render: (value: string) => displayLabel(conversionStatusLabels, value) },
    { title: 'Số tiền', dataIndex: 'orderAmount', render: (v?: number) => v == null ? '-' : money.format(v) }, { title: 'Tiền tệ', dataIndex: 'currency' },
    { title: 'Kiểm tra', dataIndex: 'validationStatus', render: (v: string) => <Tag color={v === 'Valid' ? 'green' : 'red'}>{displayLabel(validationStatusLabels, v)}</Tag> },
    { title: 'Lỗi', dataIndex: 'errorCodes', render: reconciliationReasons },
  ]
  const itemColumns: ColumnsType<ReconciliationItemDetailView> = [
    { title: 'Mã đơn hàng', dataIndex: 'orderId' }, { title: 'Kết quả', dataIndex: 'outcome', render: (v: string) => <Tag color={v === 'Matched' ? 'green' : 'orange'}>{displayLabel(matchStatusLabels, v)}</Tag> },
    { title: 'Số tiền hệ thống', dataIndex: 'systemAmount', render: (v?: number) => v == null ? '-' : money.format(v) }, { title: 'Số tiền nhà quảng cáo', dataIndex: 'uploadedAmount', render: (v?: number) => v == null ? '-' : money.format(v) },
    { title: 'Trạng thái hệ thống', dataIndex: 'systemStatus', render: (value: string) => displayLabel(conversionStatusLabels, value) }, { title: 'Trạng thái tệp', dataIndex: 'uploadedStatus', render: (value: string) => displayLabel(conversionStatusLabels, value) }, { title: 'Lý do', dataIndex: 'reasonCodes', ellipsis: true, render: reconciliationReasons },
  ]

  const openWizard = () => { form.resetFields(); form.setFieldsValue({ dateRange: [dayjs().subtract(30, 'day'), dayjs()] }); setFile(undefined); setActiveId(undefined); setUploadProgress(0); setWizardOpen(true) }
  const closeWizard = () => { if (!startMutation.isPending && !['ReadQueued', 'Reading', 'Comparing', 'CompareQueued'].includes(statusQuery.data?.stage ?? '')) setWizardOpen(false) }

  return <>
    <div className="dashboard-toolbar"><div><h1 className="page-title">Đối soát</h1><p className="page-subtitle">Tải bảng tính, kiểm tra dữ liệu và so sánh với chuyển đổi đã ghi nhận trong hệ thống.</p></div><Space><Button icon={<ReloadOutlined />} onClick={() => listQuery.refetch()}>Tải lại</Button><PermissionGuard permissions={['reconciliations.upload']}><Button type="primary" icon={<PlusOutlined />} onClick={openWizard}>Tạo đối soát</Button></PermissionGuard></Space></div>
    {listQuery.isError && <QueryError onRetry={() => listQuery.refetch()} />}
    <Card style={{ marginTop: 16 }}><Space wrap><Input allowClear prefix={<SearchOutlined />} placeholder="Tìm mã phiên" value={search} onChange={(e) => { setSearch(e.target.value); setPageIndex(1) }} /><Select allowClear showSearch optionFilterProp="label" placeholder="Chiến dịch" options={campaignOptions} value={campaignId} onChange={(v) => { setCampaignId(v); setPageIndex(1) }} style={{ width: 320 }} /></Space></Card>
    <Card style={{ marginTop: 16 }}><Table rowKey="id" columns={columns} dataSource={listQuery.data?.items ?? []} loading={listQuery.isLoading} pagination={{ current: pageIndex, pageSize, total: listQuery.data?.totalItems ?? 0, showSizeChanger: true }} onChange={(p: TablePaginationConfig) => { setPageIndex(p.current ?? 1); setPageSize(p.pageSize ?? 10) }} scroll={{ x: 1050 }} /></Card>

    <Modal title="Tạo phiên đối soát" open={wizardOpen} onCancel={closeWizard} width={1000} footer={statusQuery.data?.stage === 'Validated' ? <Space><Button onClick={closeWizard}>Đóng</Button><PermissionGuard permissions={['reconciliations.compare']}><Button type="primary" loading={compareMutation.isPending} onClick={() => compareMutation.mutate()}>Bắt đầu so sánh</Button></PermissionGuard></Space> : statusQuery.data?.stage === 'Completed' ? <Space><Button onClick={closeWizard}>Đóng</Button><Button icon={<DownloadOutlined />} onClick={() => reconciliationsApi.downloadResult(activeId!)}>Tải kết quả</Button></Space> : undefined}>
      {!activeId && <Form form={form} layout="vertical" onFinish={(v) => startMutation.mutate(v)}><Form.Item name="campaignId" label="Chiến dịch" rules={[{ required: true }]}><Select showSearch optionFilterProp="label" options={campaignOptions} /></Form.Item><Form.Item name="profileId" label="Mẫu nhập dữ liệu (tùy chọn)"><Select allowClear loading={profilesQuery.isLoading} options={profilesQuery.data?.map((x) => ({ label: `${x.name} – ${x.timezone}`, value: x.id })) ?? []} placeholder="Mẫu Excel chuẩn" /></Form.Item><Form.Item name="dateRange" label="Kỳ đối soát" rules={[{ required: true }]}><DatePicker.RangePicker style={{ width: '100%' }} /></Form.Item><Form.Item label="Tệp Excel (.xlsx)" required><Upload beforeUpload={(selected) => { setFile(selected); return false }} maxCount={1} accept=".xlsx" fileList={file ? [{ uid: file.name, name: file.name, status: 'done' }] : []} onRemove={() => { setFile(undefined); return true }}><Button icon={<UploadOutlined />}>Chọn tệp</Button></Upload></Form.Item><Button type="primary" htmlType="submit" loading={startMutation.isPending} disabled={!file}>Tải lên và kiểm tra</Button>{startMutation.isPending && <Progress percent={uploadProgress} style={{ marginTop: 16 }} />}</Form>}
      {activeId && <><Descriptions bordered size="small" column={3} items={[{ key: 'stage', label: 'Giai đoạn', children: stageLabels[statusQuery.data?.stage ?? 'UploadPending'] }, { key: 'progress', label: 'Tiến độ', children: `${statusQuery.data?.progressPercent ?? 0}%` }, { key: 'rows', label: 'Dòng hợp lệ/lỗi', children: `${statusQuery.data?.validRows ?? 0}/${statusQuery.data?.invalidRows ?? 0}` }]} />{statusQuery.data?.errorMessage && <Alert type="error" message={statusQuery.data.errorCode} description={statusQuery.data.errorMessage} style={{ marginTop: 16 }} />}{statusQuery.data?.stage === 'Validated' && <Table style={{ marginTop: 16 }} rowKey="id" size="small" columns={previewColumns} dataSource={previewQuery.data?.items ?? []} pagination={{ pageSize: 10 }} scroll={{ x: 900 }} />}{['ReadQueued', 'Reading', 'Validating', 'CompareQueued', 'Comparing'].includes(statusQuery.data?.stage ?? '') && <Progress percent={statusQuery.data?.progressPercent ?? 0} status="active" style={{ marginTop: 24 }} />}</>}
    </Modal>

    <Modal title="Chi tiết kết quả đối soát" open={Boolean(detailId)} onCancel={() => setDetailId(undefined)} width={1100} footer={<Space wrap>{detailStatusQuery.data?.stage === 'Failed' && <Button loading={retryMutation.isPending} onClick={() => retryMutation.mutate(detailId!)}>Thử lại</Button>}{detailStatusQuery.data && ['UploadPending', 'Uploaded', 'Validated', 'ReadQueued', 'CompareQueued'].includes(detailStatusQuery.data.stage) && <Button danger loading={cancelMutation.isPending} onClick={() => cancelMutation.mutate(detailId!)}>Hủy</Button>}{resultQuery.data?.downloadAvailable && <Space><Select aria-label="Định dạng xuất kết quả đối soát" value={exportFormat} options={exportFormatOptions} onChange={setExportFormat} disabled={downloadMutation.isPending} style={{ width: 160 }} /><Button icon={<DownloadOutlined />} loading={downloadMutation.isPending} onClick={() => downloadMutation.mutate({ id: detailId!, format: exportFormat })}>Xuất kết quả</Button></Space>}<Button onClick={() => setDetailId(undefined)}>Đóng</Button></Space>}>
      <Descriptions bordered size="small" column={4} items={[{ key: 'stage', label: 'Giai đoạn', children: detailStatusQuery.data ? stageLabels[detailStatusQuery.data.stage] : '-' }, { key: 'total', label: 'Tổng', children: resultQuery.data?.totalRows ?? detailStatusQuery.data?.totalRows ?? 0 }, { key: 'matched', label: 'Khớp', children: resultQuery.data?.matchedRows ?? 0 }, { key: 'mismatch', label: 'Lệch', children: resultQuery.data?.mismatchedRows ?? 0 }]} />
      {resultQuery.data && <Space style={{ margin: '16px 0' }} size="large"><Statistic title="Chỉ hệ thống" value={resultQuery.data.onlyInSystemRows} /><Statistic title="Chỉ nhà quảng cáo" value={resultQuery.data.onlyInAdvertiserRows} /><Statistic title="Dòng không hợp lệ" value={resultQuery.data.invalidRows} /></Space>}
      {detailStatusQuery.data?.errorMessage && <Alert type="error" message={detailStatusQuery.data.errorCode} description={detailStatusQuery.data.errorMessage} style={{ marginTop: 16 }} />}
      {detailStatusQuery.data?.stage === 'Completed' && <><Table rowKey="id" size="small" columns={itemColumns} dataSource={itemsQuery.data?.items ?? []} pagination={{ pageSize: 10 }} scroll={{ x: 1000 }} /><ReconciliationResolutionPanel key={detailId} sessionId={detailId!} items={itemsQuery.data?.items ?? []} onReload={() => { itemsQuery.refetch(); resultQuery.refetch() }} /></>}
    </Modal>
  </>
}
