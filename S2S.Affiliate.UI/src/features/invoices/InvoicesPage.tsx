import { QueryError } from '../../shared/components/QueryError'
import { errorMessage } from '../../shared/utils/errors'
import {
  CheckCircleOutlined,
  CloseCircleOutlined,
  DownloadOutlined,
  EyeOutlined,
  FileDoneOutlined,
  PlusOutlined,
  ReloadOutlined,
  SearchOutlined,
} from '@ant-design/icons'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { Alert, App, Button, Card, DatePicker, Form, Input, Modal, Popconfirm, Select, Space, Table, Tag, Typography } from 'antd'
import type { ColumnsType, TablePaginationConfig } from 'antd/es/table'
import dayjs, { type Dayjs } from 'dayjs'
import { useMemo, useState } from 'react'
import { useSearchParams } from 'react-router-dom'

import {
  invoicesApi,
  type GenerateInvoiceRequest,
  type InvoiceLineView,
  type InvoiceStatus,
  type InvoiceView,
  type MarkInvoicePaidRequest,
} from '../../api/invoicesApi'
import { usersApi } from '../../api/usersApi'
import { PermissionGuard } from '../../auth/PermissionGuard'
import { useAuth } from '../../auth/useAuth'
import { displayLabel, invoiceStatusLabels } from '../../shared/constants/displayLabels'
import type { QueryFilter } from '../../shared/types/api'

type GenerateInvoiceFormValue = {
  publisherId: string
  period: [Dayjs, Dayjs]
  currency: string
}

type MarkPaidFormValue = {
  paidAt: Dayjs
  paymentReference?: string
}

const statusOptions: Array<{ label: string; value: InvoiceStatus }> = [
  { label: 'Bản nháp', value: 'Draft' },
  { label: 'Đã phát hành', value: 'Issued' },
  { label: 'Đã thanh toán', value: 'Paid' },
  { label: 'Đã hủy', value: 'Cancelled' },
]

const statusColor: Record<InvoiceStatus, string> = {
  Draft: 'default',
  Issued: 'blue',
  Paid: 'green',
  Cancelled: 'red',
}

const moneyFormatter = new Intl.NumberFormat('vi-VN', {
  maximumFractionDigits: 2,
})

function saveJsonFile(fileName: string, data: unknown) {
  const blob = new Blob([JSON.stringify(data, null, 2)], { type: 'application/json' })
  const url = URL.createObjectURL(blob)
  const link = document.createElement('a')
  link.href = url
  link.download = fileName
  link.click()
  URL.revokeObjectURL(url)
}

// Đọc invoiceId từ URL để thông báo mở đúng hóa đơn, đồng thời giữ bộ lọc trong phạm vi quyền hiện tại.
export function InvoicesPage() {
  const { currentUser, hasPermission } = useAuth()
  const [searchParams, setSearchParams] = useSearchParams()
  const invoiceId = searchParams.get('invoiceId')
  const validInvoiceId = !invoiceId || /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i.test(invoiceId)
  const canReadUsers = hasPermission('users.read')
  const [generateForm] = Form.useForm<GenerateInvoiceFormValue>()
  const [paidForm] = Form.useForm<MarkPaidFormValue>()
  const { message } = App.useApp()
  const queryClient = useQueryClient()
  const [search, setSearch] = useState('')
  const [status, setStatus] = useState<InvoiceStatus | undefined>()
  const [publisherId, setPublisherId] = useState<string | undefined>()
  const [pageIndex, setPageIndex] = useState(1)
  const [pageSize, setPageSize] = useState(10)
  const [isGenerateModalOpen, setIsGenerateModalOpen] = useState(false)
  const [paidInvoice, setPaidInvoice] = useState<InvoiceView | null>(null)
  const [linesInvoice, setLinesInvoice] = useState<InvoiceView | null>(null)

  const filter = useMemo<QueryFilter>(() => {
    const conditions: QueryFilter['conditions'] = []

    if (invoiceId && validInvoiceId) {
      conditions.push({ field: 'id', operator: 'Equal', value: invoiceId })
    }

    if (status) {
      conditions.push({ field: 'status', operator: 'Equal', value: status })
    }

    if (publisherId) {
      conditions.push({ field: 'publisherId', operator: 'Equal', value: publisherId })
    }

    return {
      pageIndex,
      pageSize,
      search: search.trim() || undefined,
      conditions,
      sorts: [{ field: 'createdAt', direction: 'Desc' }],
    }
  }, [invoiceId, validInvoiceId, pageIndex, pageSize, publisherId, search, status])

  const invoicesQuery = useQuery({
    queryKey: ['invoices', currentUser?.userId, filter],
    queryFn: () => invoicesApi.search(filter),
    enabled: validInvoiceId,
  })

  const publishersQuery = useQuery({
    queryKey: ['publisher-options', currentUser?.userId],
    queryFn: () =>
      usersApi.search({
        pageIndex: 1,
        pageSize: 100,
        conditions: [{ field: 'role', operator: 'Equal', value: 'Publisher' }],
        sorts: [{ field: 'email', direction: 'Asc' }],
      }),
    retry: false,
    enabled: canReadUsers,
  })

  const linesQuery = useQuery({
    queryKey: ['invoice-lines', linesInvoice?.id],
    queryFn: () => invoicesApi.getLines(linesInvoice?.id ?? ''),
    enabled: Boolean(linesInvoice?.id),
  })

  const invalidateInvoices = () => queryClient.invalidateQueries({ queryKey: ['invoices'] })

  const generateMutation = useMutation({
    mutationFn: (request: GenerateInvoiceRequest) => invoicesApi.generate(request),
    onSuccess: async () => {
      message.success('Tạo hóa đơn thành công.')
      setIsGenerateModalOpen(false)
      generateForm.resetFields()
      await invalidateInvoices()
    },
    onError: (error) => message.error(errorMessage(error, 'Tạo hóa đơn thất bại.')),
  })

  const issueMutation = useMutation({
    mutationFn: (id: string) => invoicesApi.issue(id),
    onSuccess: async () => {
      message.success('Phát hành hóa đơn thành công.')
      await invalidateInvoices()
    },
    onError: (error) => message.error(errorMessage(error, 'Phát hành hóa đơn thất bại.')),
  })

  const paidMutation = useMutation({
    mutationFn: ({ id, request }: { id: string; request: MarkInvoicePaidRequest }) => invoicesApi.markPaid(id, request),
    onSuccess: async () => {
      message.success('Ghi nhận thanh toán thành công.')
      setPaidInvoice(null)
      paidForm.resetFields()
      await invalidateInvoices()
    },
    onError: (error) => message.error(errorMessage(error, 'Ghi nhận thanh toán thất bại.')),
  })

  const cancelMutation = useMutation({
    mutationFn: (id: string) => invoicesApi.cancel(id),
    onSuccess: async () => {
      message.success('Hủy hóa đơn thành công.')
      await invalidateInvoices()
    },
    onError: (error) => message.error(errorMessage(error, 'Hủy hóa đơn thất bại.')),
  })

  const downloadMutation = useMutation({
    mutationFn: (invoice: InvoiceView) => invoicesApi.download(invoice.id).then((data) => ({ invoice, data })),
    onSuccess: ({ invoice, data }) => {
      saveJsonFile(`invoice-${invoice.id}.json`, data)
      message.success('Đã tải dữ liệu hóa đơn.')
    },
    onError: (error) => message.error(errorMessage(error, 'Tải hóa đơn thất bại.')),
  })

  const publisherOptions =
    publishersQuery.data?.items.map((publisher) => ({
      label: `${publisher.email}${publisher.displayName ? ` - ${publisher.displayName}` : ''}`,
      value: publisher.id,
    })) ?? []

  const submitGenerate = (values: GenerateInvoiceFormValue) => {
    generateMutation.mutate({
      publisherId: values.publisherId,
      periodFrom: values.period[0].format('YYYY-MM-DD'),
      periodTo: values.period[1].format('YYYY-MM-DD'),
      currency: values.currency,
    })
  }

  const submitMarkPaid = (values: MarkPaidFormValue) => {
    if (!paidInvoice) {
      return
    }

    paidMutation.mutate({
      id: paidInvoice.id,
      request: {
        paidAt: values.paidAt.toISOString(),
        paymentReference: values.paymentReference || null,
      },
    })
  }

  const openGenerateModal = () => {
    generateForm.setFieldsValue({
      period: [dayjs().startOf('month'), dayjs().endOf('month')],
      currency: 'VND',
    })
    setIsGenerateModalOpen(true)
  }

  const handleTableChange = (pagination: TablePaginationConfig) => {
    setPageIndex(pagination.current ?? 1)
    setPageSize(pagination.pageSize ?? 10)
  }

  const columns: ColumnsType<InvoiceView> = [
    {
      title: 'Hóa đơn',
      dataIndex: 'id',
      render: (value: string, row) => (
        <Space direction="vertical" size={0}>
          <Typography.Text strong>{value}</Typography.Text>
          <Typography.Text type="secondary">{row.publisherId}</Typography.Text>
        </Space>
      ),
    },
    {
      title: 'Kỳ',
      key: 'period',
      width: 210,
      render: (_value, row) => `${dayjs(row.periodFrom).format('DD/MM/YYYY')} – ${dayjs(row.periodTo).format('DD/MM/YYYY')}`,
    },
    {
      title: 'Tổng tiền',
      dataIndex: 'totalAmount',
      align: 'right',
      width: 150,
      render: (value: number, row) => `${moneyFormatter.format(value)} ${row.currency}`,
    },
    {
      title: 'Trạng thái',
      dataIndex: 'status',
      width: 120,
      render: (value: InvoiceStatus) => <Tag color={statusColor[value]}>{displayLabel(invoiceStatusLabels, value)}</Tag>,
    },
    {
      title: 'Thời gian phát hành',
      dataIndex: 'issuedAt',
      width: 170,
      render: (value?: string | null) => (value ? new Date(value).toLocaleString('vi-VN') : '-'),
    },
    {
      title: 'Thời gian thanh toán',
      dataIndex: 'paidAt',
      width: 170,
      render: (value?: string | null) => (value ? new Date(value).toLocaleString('vi-VN') : '-'),
    },
    {
      title: 'Thao tác',
      key: 'actions',
      width: 380,
      render: (_value, row) => (
        <Space wrap>
          <Button icon={<EyeOutlined />} onClick={() => setLinesInvoice(row)}>
            Dòng
          </Button>
          <Button icon={<DownloadOutlined />} onClick={() => downloadMutation.mutate(row)} loading={downloadMutation.isPending}>
            Tải
          </Button>
          <PermissionGuard permissions={['invoices.issue']}>
            {row.status === 'Draft' ? (
              <Button icon={<FileDoneOutlined />} onClick={() => issueMutation.mutate(row.id)} loading={issueMutation.isPending}>
                Phát hành
              </Button>
            ) : null}
          </PermissionGuard>
          <PermissionGuard permissions={['invoices.mark-paid']}>
            {row.status === 'Issued' ? (
              <Button icon={<CheckCircleOutlined />} onClick={() => setPaidInvoice(row)}>
                Đã thanh toán
              </Button>
            ) : null}
          </PermissionGuard>
          <PermissionGuard permissions={['invoices.cancel']}>
            {row.status !== 'Paid' && row.status !== 'Cancelled' ? (
              <Popconfirm
                title="Hủy hóa đơn?"
                okText="Đồng ý"
                cancelText="Hủy"
                onConfirm={() => cancelMutation.mutate(row.id)}
              >
                <Button danger icon={<CloseCircleOutlined />} loading={cancelMutation.isPending}>
                  Hủy
                </Button>
              </Popconfirm>
            ) : null}
          </PermissionGuard>
        </Space>
      ),
    },
  ]

  const lineColumns: ColumnsType<InvoiceLineView> = [
    {
      title: 'Mã đơn hàng',
      dataIndex: 'orderId',
    },
    {
      title: 'Mã chuyển đổi',
      dataIndex: 'conversionId',
      ellipsis: true,
    },
    {
      title: 'Giá trị đơn hàng',
      dataIndex: 'orderAmount',
      align: 'right',
      render: (value: number, row) => `${moneyFormatter.format(value)} ${row.currency}`,
    },
    {
      title: 'Hoa hồng',
      dataIndex: 'commissionAmount',
      align: 'right',
      render: (value: number, row) => `${moneyFormatter.format(value)} ${row.currency}`,
    },
  ]

  return (
    <>
      <div className="dashboard-toolbar">
        <div>
          <h1 className="page-title">Hóa đơn</h1>
          <p className="page-subtitle">Quản lý hóa đơn nhà phân phối, phát hành, ghi nhận thanh toán và tải dữ liệu hóa đơn.</p>
        </div>
        <Space wrap>
          <Button icon={<ReloadOutlined />} disabled={!validInvoiceId} onClick={() => invoicesQuery.refetch()} loading={invoicesQuery.isFetching}>
            Tải lại
          </Button>
          <PermissionGuard permissions={['invoices.generate']}>
            <Button type="primary" icon={<PlusOutlined />} onClick={openGenerateModal}>
              Tạo hóa đơn
            </Button>
          </PermissionGuard>
        </Space>
      </div>

      {invoiceId && <Alert showIcon type={validInvoiceId ? 'info' : 'error'}
        title={validInvoiceId ? 'Đang lọc theo hóa đơn được liên kết' : 'Mã hóa đơn trong liên kết không hợp lệ'}
        description={validInvoiceId ? invoiceId : 'Bỏ lọc để quay về danh sách hóa đơn của bạn.'}
        action={<Button onClick={() => {
          setSearchParams((previous) => { const next = new URLSearchParams(previous); next.delete('invoiceId'); return next })
          setPageIndex(1)
        }}>Bỏ lọc hóa đơn</Button>} />}
      {invoicesQuery.isError && <QueryError onRetry={() => invoicesQuery.refetch()} />}
      <Card style={{ marginTop: 16 }}>
        <Space wrap>
          <Input
            allowClear
            placeholder="Tìm theo mã hóa đơn"
            prefix={<SearchOutlined />}
            value={search}
            style={{ width: 260 }}
            onChange={(event) => {
              setSearch(event.target.value)
              setPageIndex(1)
            }}
          />
          <Select
            allowClear
            placeholder="Trạng thái"
            value={status}
            options={statusOptions}
            style={{ width: 180 }}
            onChange={(value) => {
              setStatus(value)
              setPageIndex(1)
            }}
          />
          {canReadUsers && <Select
            allowClear
            showSearch
            placeholder="Nhà phân phối"
            value={publisherId}
            options={publisherOptions}
            loading={publishersQuery.isLoading}
            optionFilterProp="label"
            style={{ width: 320 }}
            onChange={(value) => {
              setPublisherId(value)
              setPageIndex(1)
            }}
          />}
          <Button icon={<SearchOutlined />} disabled={!validInvoiceId} onClick={() => invoicesQuery.refetch()}>
            Tìm
          </Button>
        </Space>
      </Card>

      <Card style={{ marginTop: 16 }}>
        <Table<InvoiceView>
          rowKey="id"
          columns={columns}
          dataSource={validInvoiceId ? invoicesQuery.data?.items ?? [] : []}
          loading={invoicesQuery.isLoading || invoicesQuery.isFetching}
          onChange={handleTableChange}
          pagination={{
            current: invoicesQuery.data?.pageIndex ?? pageIndex,
            pageSize: invoicesQuery.data?.pageSize ?? pageSize,
            total: validInvoiceId ? invoicesQuery.data?.totalItems ?? 0 : 0,
            showSizeChanger: true,
          }}
          scroll={{ x: 1300 }}
        />
      </Card>

      <Modal
        title="Tạo hóa đơn"
        open={isGenerateModalOpen}
        okText="Tạo hóa đơn"
        cancelText="Hủy"
        onCancel={() => setIsGenerateModalOpen(false)}
        onOk={() => generateForm.submit()}
        confirmLoading={generateMutation.isPending}
        destroyOnHidden
      >
        <Form<GenerateInvoiceFormValue> form={generateForm} layout="vertical" onFinish={submitGenerate}>
          <Form.Item label="Nhà phân phối" name="publisherId" rules={[{ required: true, message: 'Chọn nhà phân phối' }]}>
            <Select
              showSearch
              loading={publishersQuery.isLoading}
              options={publisherOptions}
              optionFilterProp="label"
              placeholder="Chọn nhà phân phối"
            />
          </Form.Item>
          <Form.Item label="Tiền tệ" name="currency" rules={[{ required: true, message: 'Chọn tiền tệ' }]}>
            <Select options={['VND', 'USD', 'EUR'].map((currency) => ({ label: currency, value: currency }))} />
          </Form.Item>
          <Form.Item label="Kỳ hóa đơn" name="period" rules={[{ required: true, message: 'Chọn kỳ hóa đơn' }]}>
            <DatePicker.RangePicker format="DD/MM/YYYY" style={{ width: '100%' }} />
          </Form.Item>
        </Form>
      </Modal>

      <Modal
        title="Ghi nhận thanh toán"
        open={Boolean(paidInvoice)}
        okText="Ghi nhận"
        cancelText="Hủy"
        onCancel={() => setPaidInvoice(null)}
        onOk={() => paidForm.submit()}
        confirmLoading={paidMutation.isPending}
        destroyOnHidden
      >
        <Form<MarkPaidFormValue>
          form={paidForm}
          layout="vertical"
          onFinish={submitMarkPaid}
          initialValues={{ paidAt: dayjs() }}
        >
          <Form.Item label="Thời gian thanh toán" name="paidAt" rules={[{ required: true, message: 'Chọn thời gian' }]}>
            <DatePicker showTime format="DD/MM/YYYY HH:mm" style={{ width: '100%' }} />
          </Form.Item>
          <Form.Item label="Mã tham chiếu" name="paymentReference">
            <Input placeholder="BANK-TRANSFER-001" />
          </Form.Item>
        </Form>
      </Modal>

      <Modal
        title="Dòng hóa đơn"
        open={Boolean(linesInvoice)}
        onCancel={() => setLinesInvoice(null)}
        footer={<Button onClick={() => setLinesInvoice(null)}>Đóng</Button>}
        width={900}
      >
        <Table<InvoiceLineView>
          rowKey="id"
          columns={lineColumns}
          dataSource={linesQuery.data ?? []}
          loading={linesQuery.isLoading || linesQuery.isFetching}
          pagination={{ pageSize: 8 }}
          scroll={{ x: 850 }}
        />
      </Modal>
    </>
  )
}
