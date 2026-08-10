import {
  CheckCircleOutlined,
  EyeOutlined,
  FileSearchOutlined,
  PlusOutlined,
  ReloadOutlined,
  SearchOutlined,
} from '@ant-design/icons'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { App, Button, Card, DatePicker, Form, Input, Modal, Popconfirm, Select, Space, Table, Tag, Typography } from 'antd'
import type { ColumnsType, TablePaginationConfig } from 'antd/es/table'
import dayjs, { type Dayjs } from 'dayjs'
import { useMemo, useState } from 'react'

import { campaignsApi } from '../../api/campaignsApi'
import {
  reconciliationsApi,
  type AsyncTaskStatus,
  type CreateReconciliationRequest,
  type ReconciliationItemView,
  type ReconciliationView,
} from '../../api/reconciliationsApi'
import { PermissionGuard } from '../../auth/PermissionGuard'
import { displayLabel, matchStatusLabels, taskStatusLabels } from '../../shared/constants/displayLabels'
import type { QueryFilter } from '../../shared/types/api'

type ReconciliationFormValue = {
  campaignId: string
  dateRange: [Dayjs, Dayjs]
  fileName: string
  objectStorageKey: string
}

const statusOptions: Array<{ label: string; value: AsyncTaskStatus }> = [
  { label: 'Đang chờ', value: 'Pending' },
  { label: 'Đang xử lý', value: 'Running' },
  { label: 'Hoàn thành', value: 'Completed' },
  { label: 'Thất bại', value: 'Failed' },
  { label: 'Đã hủy', value: 'Cancelled' },
]

const statusColor: Record<AsyncTaskStatus, string> = {
  Pending: 'orange',
  Running: 'blue',
  Completed: 'green',
  Failed: 'red',
  Cancelled: 'default',
}

const moneyFormatter = new Intl.NumberFormat('vi-VN', {
  maximumFractionDigits: 0,
})

export function ReconciliationsPage() {
  const [form] = Form.useForm<ReconciliationFormValue>()
  const { message } = App.useApp()
  const queryClient = useQueryClient()
  const [search, setSearch] = useState('')
  const [status, setStatus] = useState<AsyncTaskStatus | undefined>()
  const [campaignId, setCampaignId] = useState<string | undefined>()
  const [pageIndex, setPageIndex] = useState(1)
  const [pageSize, setPageSize] = useState(10)
  const [isCreateModalOpen, setIsCreateModalOpen] = useState(false)
  const [itemsReconciliation, setItemsReconciliation] = useState<ReconciliationView | null>(null)

  const filter = useMemo<QueryFilter>(() => {
    const conditions: QueryFilter['conditions'] = []

    if (status) {
      conditions.push({ field: 'status', operator: 'Equal', value: status })
    }

    if (campaignId) {
      conditions.push({ field: 'campaignId', operator: 'Equal', value: campaignId })
    }

    return {
      pageIndex,
      pageSize,
      search: search.trim() || undefined,
      conditions,
      sorts: [{ field: 'createdAt', direction: 'Desc' }],
    }
  }, [campaignId, pageIndex, pageSize, search, status])

  const reconciliationsQuery = useQuery({
    queryKey: ['reconciliations', filter],
    queryFn: () => reconciliationsApi.search(filter),
  })

  const campaignsQuery = useQuery({
    queryKey: ['campaign-options-all'],
    queryFn: () =>
      campaignsApi.search({
        pageIndex: 1,
        pageSize: 100,
        sorts: [{ field: 'name', direction: 'Asc' }],
      }),
  })

  const itemsQuery = useQuery({
    queryKey: ['reconciliation-items', itemsReconciliation?.id],
    queryFn: () => reconciliationsApi.getItems(itemsReconciliation?.id ?? ''),
    enabled: Boolean(itemsReconciliation?.id),
  })

  const invalidateReconciliations = () => queryClient.invalidateQueries({ queryKey: ['reconciliations'] })

  const createMutation = useMutation({
    mutationFn: (request: CreateReconciliationRequest) => reconciliationsApi.create(request),
    onSuccess: async () => {
      message.success('Tạo yêu cầu đối soát thành công.')
      setIsCreateModalOpen(false)
      form.resetFields()
      await invalidateReconciliations()
    },
    onError: (error) => message.error(error instanceof Error ? error.message : 'Tạo yêu cầu đối soát thất bại.'),
  })

  const applyMutation = useMutation({
    mutationFn: (id: string) => reconciliationsApi.apply(id),
    onSuccess: async () => {
      message.success('Áp dụng kết quả đối soát thành công.')
      await invalidateReconciliations()
    },
    onError: (error) => message.error(error instanceof Error ? error.message : 'Áp dụng kết quả đối soát thất bại.'),
  })

  const campaignOptions =
    campaignsQuery.data?.items.map((campaign) => ({
      label: `${campaign.name} (${campaign.campaignCode})`,
      value: campaign.id,
    })) ?? []

  const openCreateModal = () => {
    form.setFieldsValue({
      dateRange: [dayjs().subtract(30, 'day'), dayjs()],
    })
    setIsCreateModalOpen(true)
  }

  const submitCreate = (values: ReconciliationFormValue) => {
    createMutation.mutate({
      campaignId: values.campaignId,
      fromDate: values.dateRange[0].format('YYYY-MM-DD'),
      toDate: values.dateRange[1].format('YYYY-MM-DD'),
      fileName: values.fileName,
      objectStorageKey: values.objectStorageKey,
    })
  }

  const handleTableChange = (pagination: TablePaginationConfig) => {
    setPageIndex(pagination.current ?? 1)
    setPageSize(pagination.pageSize ?? 10)
  }

  const columns: ColumnsType<ReconciliationView> = [
    {
      title: 'Đối soát',
      dataIndex: 'id',
      render: (value: string, row) => (
        <Space direction="vertical" size={0}>
          <Typography.Text strong>{value}</Typography.Text>
          <Typography.Text type="secondary">{row.campaignId}</Typography.Text>
        </Space>
      ),
    },
    {
      title: 'Kỳ đối soát',
      key: 'period',
      width: 210,
      render: (_value, row) => `${row.fromDate} - ${row.toDate}`,
    },
    {
      title: 'Trạng thái',
      dataIndex: 'status',
      width: 120,
      render: (value: AsyncTaskStatus) => <Tag color={statusColor[value]}>{displayLabel(taskStatusLabels, value)}</Tag>,
    },
    {
      title: 'Tổng dòng',
      dataIndex: 'totalRows',
      align: 'right',
      width: 110,
    },
    {
      title: 'Khop',
      dataIndex: 'matchedRows',
      align: 'right',
      width: 100,
    },
    {
      title: 'Lệch',
      dataIndex: 'mismatchedRows',
      align: 'right',
      width: 100,
    },
    {
      title: 'Ngày tạo',
      dataIndex: 'createdAt',
      width: 180,
      render: (value: string) => new Date(value).toLocaleString('vi-VN'),
    },
    {
      title: 'Thao tác',
      key: 'actions',
      width: 240,
      render: (_value, row) => (
        <Space wrap>
          <Button icon={<EyeOutlined />} onClick={() => setItemsReconciliation(row)}>
            Dòng
          </Button>
          <PermissionGuard permissions={['reconciliations.apply']}>
            {row.status === 'Completed' ? (
              <Popconfirm
                title="Áp dụng kết quả đối soát?"
                okText="Đồng ý"
                cancelText="Hủy"
                onConfirm={() => applyMutation.mutate(row.id)}
              >
                <Button icon={<CheckCircleOutlined />} loading={applyMutation.isPending}>
                  Áp dụng
                </Button>
              </Popconfirm>
            ) : null}
          </PermissionGuard>
        </Space>
      ),
    },
  ]

  const itemColumns: ColumnsType<ReconciliationItemView> = [
    {
      title: 'Order ID',
      dataIndex: 'orderId',
    },
    {
      title: 'Trạng thái khớp',
      dataIndex: 'matchStatus',
      width: 150,
      render: (value: string) => <Tag color={value === 'Matched' ? 'green' : 'orange'}>{displayLabel(matchStatusLabels, value)}</Tag>,
    },
    {
      title: 'Số tiền hệ thống',
      dataIndex: 'systemAmount',
      align: 'right',
      render: (value?: number | null) => (value == null ? '-' : moneyFormatter.format(value)),
    },
    {
      title: 'Số tiền tải lên',
      dataIndex: 'uploadedAmount',
      align: 'right',
      render: (value?: number | null) => (value == null ? '-' : moneyFormatter.format(value)),
    },
    {
      title: 'Lý do',
      dataIndex: 'reason',
      ellipsis: true,
      render: (value?: string | null) => value || '-',
    },
  ]

  return (
    <>
      <div className="dashboard-toolbar">
        <div>
          <h1 className="page-title">Đối soát</h1>
          <p className="page-subtitle">Tạo yêu cầu đối soát, xem dòng đối soát và áp dụng kết quả sau khi xử lý.</p>
        </div>
        <Space wrap>
          <Button
            icon={<ReloadOutlined />}
            onClick={() => reconciliationsQuery.refetch()}
            loading={reconciliationsQuery.isFetching}
          >
            Tải lại
          </Button>
          <PermissionGuard permissions={['reconciliations.create']}>
            <Button type="primary" icon={<PlusOutlined />} onClick={openCreateModal}>
              Tạo đối soát
            </Button>
          </PermissionGuard>
        </Space>
      </div>

      <Card style={{ marginTop: 16 }}>
        <Space wrap>
          <Input
            allowClear
            placeholder="Tìm theo mã đối soát"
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
          <Select
            allowClear
            showSearch
            placeholder="Chiến dịch"
            value={campaignId}
            options={campaignOptions}
            loading={campaignsQuery.isLoading}
            optionFilterProp="label"
            style={{ width: 320 }}
            onChange={(value) => {
              setCampaignId(value)
              setPageIndex(1)
            }}
          />
          <Button icon={<SearchOutlined />} onClick={() => reconciliationsQuery.refetch()}>
            Tìm
          </Button>
        </Space>
      </Card>

      <Card style={{ marginTop: 16 }}>
        <Table<ReconciliationView>
          rowKey="id"
          columns={columns}
          dataSource={reconciliationsQuery.data?.items ?? []}
          loading={reconciliationsQuery.isLoading || reconciliationsQuery.isFetching}
          onChange={handleTableChange}
          pagination={{
            current: reconciliationsQuery.data?.pageIndex ?? pageIndex,
            pageSize: reconciliationsQuery.data?.pageSize ?? pageSize,
            total: reconciliationsQuery.data?.totalItems ?? 0,
            showSizeChanger: true,
          }}
          scroll={{ x: 1200 }}
        />
      </Card>

      <Modal
        title={
          <Space>
            <FileSearchOutlined />
            Tạo yêu cầu đối soát
          </Space>
        }
        open={isCreateModalOpen}
        okText="Tạo đối soát"
        cancelText="Hủy"
        onCancel={() => setIsCreateModalOpen(false)}
        onOk={() => form.submit()}
        confirmLoading={createMutation.isPending}
        destroyOnHidden
        width={680}
      >
        <Form<ReconciliationFormValue> form={form} layout="vertical" onFinish={submitCreate}>
          <Form.Item label="Chiến dịch" name="campaignId" rules={[{ required: true, message: 'Chọn chiến dịch' }]}>
            <Select
              showSearch
              loading={campaignsQuery.isLoading}
              options={campaignOptions}
              optionFilterProp="label"
              placeholder="Chọn chiến dịch"
            />
          </Form.Item>

          <Form.Item label="Kỳ đối soát" name="dateRange" rules={[{ required: true, message: 'Chọn kỳ đối soát' }]}>
            <DatePicker.RangePicker style={{ width: '100%' }} />
          </Form.Item>

          <Form.Item label="Tên file" name="fileName" rules={[{ required: true, message: 'Nhập tên file' }]}>
            <Input placeholder="reconciliation-june.csv" />
          </Form.Item>

          <Form.Item
            label="Object storage key"
            name="objectStorageKey"
            rules={[{ required: true, message: 'Nhập khóa lưu trữ file' }]}
          >
            <Input placeholder="reconciliations/reconciliation-june.csv" />
          </Form.Item>
        </Form>
      </Modal>

      <Modal
        title="Dòng đối soát"
        open={Boolean(itemsReconciliation)}
        onCancel={() => setItemsReconciliation(null)}
        footer={<Button onClick={() => setItemsReconciliation(null)}>Đóng</Button>}
        width={920}
      >
        <Table<ReconciliationItemView>
          rowKey="id"
          columns={itemColumns}
          dataSource={itemsQuery.data ?? []}
          loading={itemsQuery.isLoading || itemsQuery.isFetching}
          pagination={{ pageSize: 8 }}
          scroll={{ x: 850 }}
        />
      </Modal>
    </>
  )
}
