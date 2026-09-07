import {
  CheckCircleOutlined,
  CloseCircleOutlined,
  EyeOutlined,
  ReloadOutlined,
  SearchOutlined,
  SafetyCertificateOutlined,
} from '@ant-design/icons'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import {
  App,
  Button,
  Card,
  Descriptions,
  Form,
  Input,
  InputNumber,
  Modal,
  Progress,
  Select,
  Space,
  Table,
  Tag,
  Typography,
} from 'antd'
import type { ColumnsType, TablePaginationConfig } from 'antd/es/table'
import { useMemo, useState } from 'react'

import { campaignsApi } from '../../api/campaignsApi'
import {
  conversionsApi,
  type ConversionStatus,
  type ConversionView,
  type RejectConversionRequest,
} from '../../api/conversionsApi'
import { PermissionGuard } from '../../auth/PermissionGuard'
import { conversionStatusLabels, displayLabel } from '../../shared/constants/displayLabels'
import type { QueryFilter } from '../../shared/types/api'

type ReviewAction = 'approve' | 'reject'

type ReviewFormValue = {
  note?: string
  reason?: string
}

const statusOptions: Array<{ label: string; value: ConversionStatus }> = [
  { label: 'Chờ duyệt', value: 'Pending' },
  { label: 'Đã duyệt', value: 'Approved' },
  { label: 'Đã từ chối', value: 'Rejected' },
  { label: 'Gian lận', value: 'Fraud' },
  { label: 'Đã thanh toán', value: 'Paid' },
]

const statusColor: Record<ConversionStatus, string> = {
  Pending: 'orange',
  Approved: 'green',
  Rejected: 'red',
  Fraud: 'volcano',
  Paid: 'blue',
}

const moneyFormatter = new Intl.NumberFormat('vi-VN', {
  maximumFractionDigits: 0,
})

function fraudColor(score: number) {
  if (score >= 70) {
    return '#dc2626'
  }

  if (score >= 40) {
    return '#f59e0b'
  }

  return '#059669'
}

export function ConversionsPage() {
  const [reviewForm] = Form.useForm<ReviewFormValue>()
  const { message } = App.useApp()
  const queryClient = useQueryClient()
  const [search, setSearch] = useState('')
  const [status, setStatus] = useState<ConversionStatus | undefined>()
  const [campaignId, setCampaignId] = useState<string | undefined>()
  const [pageIndex, setPageIndex] = useState(1)
  const [pageSize, setPageSize] = useState(10)
  const [selectedRowKeys, setSelectedRowKeys] = useState<React.Key[]>([])
  const [detailConversion, setDetailConversion] = useState<ConversionView | null>(null)
  const [reviewConversion, setReviewConversion] = useState<ConversionView | null>(null)
  const [reviewAction, setReviewAction] = useState<ReviewAction>('approve')
  const [isReviewModalOpen, setIsReviewModalOpen] = useState(false)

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
      sorts: [{ field: 'convertedAt', direction: 'Desc' }],
    }
  }, [campaignId, pageIndex, pageSize, search, status])

  const conversionsQuery = useQuery({
    queryKey: ['conversions', filter],
    queryFn: () => conversionsApi.search(filter),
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

  const invalidateConversions = () => queryClient.invalidateQueries({ queryKey: ['conversions'] })

  const approveMutation = useMutation({
    mutationFn: ({ id, note }: { id: string; note?: string | null }) => conversionsApi.approve(id, { note }),
    onSuccess: async () => {
      message.success('Duyệt chuyển đổi thành công.')
      closeReviewModal()
      await invalidateConversions()
    },
    onError: (error) => message.error(error instanceof Error ? error.message : 'Duyệt chuyển đổi thất bại.'),
  })

  const rejectMutation = useMutation({
    mutationFn: ({ id, request }: { id: string; request: RejectConversionRequest }) => conversionsApi.reject(id, request),
    onSuccess: async () => {
      message.success('Từ chối chuyển đổi thành công.')
      closeReviewModal()
      await invalidateConversions()
    },
    onError: (error) => message.error(error instanceof Error ? error.message : 'Từ chối chuyển đổi thất bại.'),
  })

  const bulkApproveMutation = useMutation({
    mutationFn: (conversionIds: string[]) => conversionsApi.bulkApprove({ conversionIds, note: 'Duyệt hàng loạt từ giao diện' }),
    onSuccess: async () => {
      message.success('Duyệt hàng loạt chuyển đổi thành công.')
      setSelectedRowKeys([])
      await invalidateConversions()
    },
    onError: (error) => message.error(error instanceof Error ? error.message : 'Duyệt hàng loạt thất bại.'),
  })

  const campaignOptions =
    campaignsQuery.data?.items.map((campaign) => ({
      label: `${campaign.name} (${campaign.campaignCode})`,
      value: campaign.id,
    })) ?? []

  const openReviewModal = (conversion: ConversionView, action: ReviewAction) => {
    setReviewConversion(conversion)
    setReviewAction(action)
    reviewForm.resetFields()
    setIsReviewModalOpen(true)
  }

  const closeReviewModal = () => {
    setIsReviewModalOpen(false)
    setReviewConversion(null)
    reviewForm.resetFields()
  }

  const submitReview = (values: ReviewFormValue) => {
    if (!reviewConversion) {
      return
    }

    if (reviewAction === 'approve') {
      approveMutation.mutate({ id: reviewConversion.id, note: values.note || null })
      return
    }

    rejectMutation.mutate({
      id: reviewConversion.id,
      request: {
        reason: values.reason ?? '',
      },
    })
  }

  const handleTableChange = (pagination: TablePaginationConfig) => {
    setPageIndex(pagination.current ?? 1)
    setPageSize(pagination.pageSize ?? 10)
  }

  const columns: ColumnsType<ConversionView> = [
    {
      title: 'Đơn hàng',
      dataIndex: 'orderId',
      render: (value: string, row) => (
        <Space direction="vertical" size={0}>
          <Typography.Text strong>{value}</Typography.Text>
          <Typography.Text type="secondary">{row.id}</Typography.Text>
        </Space>
      ),
    },
    {
      title: 'Campaign ID',
      dataIndex: 'campaignId',
      ellipsis: true,
      width: 260,
    },
    {
      title: 'Hàng hóa',
      key: 'products',
      width: 220,
      render: (_value, row) => row.items?.length
        ? `${row.items[0].productName}${row.items.length > 1 ? ` +${row.items.length - 1}` : ''}`
        : row.productName ?? 'Không có',
    },
    {
      title: 'Giá trị đơn',
      dataIndex: 'orderAmount',
      align: 'right',
      width: 140,
      render: (value: number) => moneyFormatter.format(value),
    },
    {
      title: 'Hoa hồng',
      dataIndex: 'commissionAmount',
      align: 'right',
      width: 140,
      render: (value: number) => moneyFormatter.format(value),
    },
    {
      title: 'Gian lận',
      dataIndex: 'fraudScore',
      width: 140,
      render: (value: number) => (
        <Progress percent={Math.round(value)} size="small" strokeColor={fraudColor(value)} />
      ),
    },
    {
      title: 'Trạng thái',
      dataIndex: 'status',
      width: 120,
      render: (value: ConversionStatus) => <Tag color={statusColor[value]}>{displayLabel(conversionStatusLabels, value)}</Tag>,
    },
    {
      title: 'Thời gian chuyển đổi',
      dataIndex: 'convertedAt',
      width: 180,
      render: (value: string) => new Date(value).toLocaleString('vi-VN'),
    },
    {
      title: 'Thao tác',
      key: 'actions',
      width: 260,
      render: (_value, row) => (
        <Space wrap>
          <Button icon={<EyeOutlined />} onClick={() => setDetailConversion(row)}>
            Xem
          </Button>
          {row.status === 'Pending' ? (
            <>
              <PermissionGuard permissions={['conversions.approve']}>
                <Button icon={<CheckCircleOutlined />} onClick={() => openReviewModal(row, 'approve')}>
                  Duyệt
                </Button>
              </PermissionGuard>
              <PermissionGuard permissions={['conversions.reject']}>
                <Button danger icon={<CloseCircleOutlined />} onClick={() => openReviewModal(row, 'reject')}>
                  Từ chối
                </Button>
              </PermissionGuard>
            </>
          ) : null}
        </Space>
      ),
    },
  ]

  const selectedPendingIds = selectedRowKeys
    .map(String)
    .filter((id) => conversionsQuery.data?.items.some((item) => item.id === id && item.status === 'Pending'))
  const isReviewing = approveMutation.isPending || rejectMutation.isPending

  return (
    <>
      <div className="dashboard-toolbar">
        <div>
          <h1 className="page-title">Quản lý chuyển đổi</h1>
          <p className="page-subtitle">Theo dõi chuyển đổi, điểm gian lận và xử lý duyệt/từ chối các chuyển đổi đang chờ.</p>
        </div>
        <Space wrap>
          <Button icon={<ReloadOutlined />} onClick={() => conversionsQuery.refetch()} loading={conversionsQuery.isFetching}>
            Tải lại
          </Button>
          <PermissionGuard permissions={['conversions.approve']}>
            <Button
              type="primary"
              icon={<CheckCircleOutlined />}
              disabled={selectedPendingIds.length === 0}
              loading={bulkApproveMutation.isPending}
              onClick={() => bulkApproveMutation.mutate(selectedPendingIds)}
            >
              Duyệt đã chọn
            </Button>
          </PermissionGuard>
        </Space>
      </div>

      <Card style={{ marginTop: 16 }}>
        <Space wrap>
          <Input
            allowClear
            placeholder="Tìm theo mã đơn hàng"
            prefix={<SearchOutlined />}
            value={search}
            style={{ width: 280 }}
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
          <Button icon={<SearchOutlined />} onClick={() => conversionsQuery.refetch()}>
            Tìm
          </Button>
        </Space>
      </Card>

      <Card style={{ marginTop: 16 }}>
        <Table<ConversionView>
          rowKey="id"
          columns={columns}
          dataSource={conversionsQuery.data?.items ?? []}
          loading={conversionsQuery.isLoading || conversionsQuery.isFetching}
          onChange={handleTableChange}
          rowSelection={{
            selectedRowKeys,
            onChange: setSelectedRowKeys,
            getCheckboxProps: (record) => ({
              disabled: record.status !== 'Pending',
            }),
          }}
          pagination={{
            current: conversionsQuery.data?.pageIndex ?? pageIndex,
            pageSize: conversionsQuery.data?.pageSize ?? pageSize,
            total: conversionsQuery.data?.totalItems ?? 0,
            showSizeChanger: true,
          }}
          scroll={{ x: 1300 }}
        />
      </Card>

      <Modal
        title={reviewAction === 'approve' ? 'Duyệt chuyển đổi' : 'Từ chối chuyển đổi'}
        open={isReviewModalOpen}
        okText={reviewAction === 'approve' ? 'Duyệt' : 'Từ chối'}
        okButtonProps={{ danger: reviewAction === 'reject' }}
        cancelText="Hủy"
        onCancel={closeReviewModal}
        onOk={() => reviewForm.submit()}
        confirmLoading={isReviewing}
        destroyOnHidden
      >
        <Form<ReviewFormValue> form={reviewForm} layout="vertical" onFinish={submitReview}>
          {reviewAction === 'approve' ? (
            <Form.Item label="Ghi chú" name="note">
              <Input.TextArea rows={3} placeholder="Ghi chú khi duyệt" />
            </Form.Item>
          ) : (
            <Form.Item label="Lý do từ chối" name="reason" rules={[{ required: true, message: 'Nhập lý do từ chối' }]}>
              <Input.TextArea rows={3} placeholder="Lý do từ chối chuyển đổi" />
            </Form.Item>
          )}
        </Form>
      </Modal>

      <Modal
        title="Chi tiết chuyển đổi"
        open={Boolean(detailConversion)}
        onCancel={() => setDetailConversion(null)}
        footer={<Button onClick={() => setDetailConversion(null)}>Đóng</Button>}
        width={760}
      >
        {detailConversion ? (
          <Descriptions bordered column={1} size="middle">
            <Descriptions.Item label="Order ID">{detailConversion.orderId}</Descriptions.Item>
            <Descriptions.Item label="Campaign ID">{detailConversion.campaignId}</Descriptions.Item>
            <Descriptions.Item label="Click ID">{detailConversion.clickId ?? 'Không có'}</Descriptions.Item>
            <Descriptions.Item label="Giá trị đơn hàng">{moneyFormatter.format(detailConversion.orderAmount)}</Descriptions.Item>
            <Descriptions.Item label="Hoa hồng">
              {moneyFormatter.format(detailConversion.commissionAmount)}
            </Descriptions.Item>
            <Descriptions.Item label="Hàng hóa">
              {detailConversion.items?.length ? (
                <Table
                  rowKey="id"
                  size="small"
                  pagination={false}
                  dataSource={detailConversion.items}
                  columns={[
                    { title: 'SKU', dataIndex: 'sku' },
                    { title: 'Sản phẩm', dataIndex: 'productName' },
                    { title: 'SL', dataIndex: 'quantity', align: 'right' },
                    { title: 'Đơn giá', dataIndex: 'unitPrice', align: 'right', render: (value: number) => moneyFormatter.format(value) },
                    { title: 'Giảm giá', dataIndex: 'discountAmount', align: 'right', render: (value: number) => moneyFormatter.format(value) },
                    { title: 'Thành tiền', dataIndex: 'lineAmount', align: 'right', render: (value: number) => moneyFormatter.format(value) },
                  ]}
                />
              ) : detailConversion.productName ? (
                `${detailConversion.productName} (${detailConversion.productSku ?? '-'})`
              ) : 'Không có'}
            </Descriptions.Item>
            <Descriptions.Item label="Điểm gian lận">
              <Space>
                <SafetyCertificateOutlined style={{ color: fraudColor(detailConversion.fraudScore) }} />
                <InputNumber value={detailConversion.fraudScore} readOnly controls={false} />
              </Space>
            </Descriptions.Item>
            <Descriptions.Item label="Trạng thái">
              <Tag color={statusColor[detailConversion.status]}>
                {displayLabel(conversionStatusLabels, detailConversion.status)}
              </Tag>
            </Descriptions.Item>
            <Descriptions.Item label="Thời gian chuyển đổi">
              {new Date(detailConversion.convertedAt).toLocaleString('vi-VN')}
            </Descriptions.Item>
          </Descriptions>
        ) : null}
      </Modal>
    </>
  )
}
