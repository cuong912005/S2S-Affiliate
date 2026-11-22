import { QueryError } from '../../shared/components/QueryError'
import { errorMessage } from '../../shared/utils/errors'
import {
  CheckCircleOutlined,
  CloseCircleOutlined,
  DollarOutlined,
  EditOutlined,
  EyeOutlined,
  ReloadOutlined,
  SafetyCertificateOutlined,
  SearchOutlined,
  StopOutlined,
  UndoOutlined,
  WarningOutlined,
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
import { conversionsApi, type ConversionStatus, type ConversionView } from '../../api/conversionsApi'
import { PermissionGuard } from '../../auth/PermissionGuard'
import { conversionStatusLabels, displayLabel } from '../../shared/constants/displayLabels'
import type { QueryFilter } from '../../shared/types/api'
import { canRunAction, type ReviewAction } from './conversionReview'

type ReviewFormValue = {
  note?: string
  reason?: string
  amount?: number
}

const statusOptions: Array<{ label: string; value: ConversionStatus }> = [
  { label: 'Chờ duyệt', value: 'Pending' },
  { label: 'Đã duyệt', value: 'Approved' },
  { label: 'Đã từ chối', value: 'Rejected' },
  { label: 'Gian lận', value: 'Fraud' },
  { label: 'Đã hủy', value: 'Cancelled' },
  { label: 'Đã hoàn tiền', value: 'Refunded' },
  { label: 'Hoàn tiền một phần', value: 'PartiallyRefunded' },
  { label: 'Đã thanh toán', value: 'Paid' },
]

const statusColor: Record<ConversionStatus, string> = {
  Pending: 'orange',
  Approved: 'green',
  Rejected: 'red',
  Fraud: 'volcano',
  Paid: 'blue',
  Cancelled: 'default',
  Refunded: 'purple',
  PartiallyRefunded: 'magenta',
}

const actionTitle: Record<ReviewAction, string> = {
  approve: 'Duyệt chuyển đổi',
  reject: 'Từ chối chuyển đổi',
  fraud: 'Đánh dấu gian lận',
  cancel: 'Hủy chuyển đổi',
  refund: 'Hoàn tiền',
  adjustRevenue: 'Điều chỉnh doanh thu hoa hồng',
  adjustSaleAmount: 'Điều chỉnh giá trị đơn hàng',
}

const moneyFormatter = new Intl.NumberFormat('vi-VN', { maximumFractionDigits: 2 })

function fraudColor(score: number) {
  if (score >= 70) return '#dc2626'
  if (score >= 40) return '#f59e0b'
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
  const [selectedVersions, setSelectedVersions] = useState<Record<string, string>>({})
  const [detailConversion, setDetailConversion] = useState<ConversionView | null>(null)
  const [reviewConversion, setReviewConversion] = useState<ConversionView | null>(null)
  const [reviewAction, setReviewAction] = useState<ReviewAction>('approve')

  const filter = useMemo<QueryFilter>(() => {
    const conditions: QueryFilter['conditions'] = []
    if (status) conditions.push({ field: 'status', operator: 'Equal', value: status })
    if (campaignId) conditions.push({ field: 'campaignId', operator: 'Equal', value: campaignId })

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
    queryFn: () => campaignsApi.search({ pageIndex: 1, pageSize: 100, sorts: [{ field: 'name', direction: 'Asc' }] }),
  })

  const closeReviewModal = () => {
    setReviewConversion(null)
    reviewForm.resetFields()
  }

  const actionMutation = useMutation({
    mutationFn: async ({ id, action, values, rowVersion }: { id: string; action: ReviewAction; values: ReviewFormValue; rowVersion: string }) => {
      const reason = values.reason?.trim() ?? ''
      const amount = values.amount ?? 0

      switch (action) {
        case 'approve': return conversionsApi.approve(id, { note: values.note?.trim() || null, rowVersion })
        case 'reject': return conversionsApi.reject(id, { reason, rowVersion })
        case 'fraud': return conversionsApi.markFraud(id, { reason, rowVersion })
        case 'cancel': return conversionsApi.cancel(id, { reason, rowVersion })
        case 'refund': return conversionsApi.refund(id, { refundAmount: amount, reason, rowVersion })
        case 'adjustRevenue': return conversionsApi.adjustRevenue(id, { amount, reason, rowVersion })
        case 'adjustSaleAmount': return conversionsApi.adjustSaleAmount(id, { amount, reason, rowVersion })
      }
    },
    onSuccess: async () => {
      message.success('Cập nhật chuyển đổi thành công.')
      closeReviewModal()
      setDetailConversion(null)
      await queryClient.invalidateQueries({ queryKey: ['conversions'] })
    },
    onError: (error) => message.error(errorMessage(error, 'Cập nhật chuyển đổi thất bại.')),
  })

  const bulkApproveMutation = useMutation({
    mutationFn: (conversionIds: string[]) => conversionsApi.bulkApprove({ conversionIds, note: 'Duyệt hàng loạt từ giao diện', rowVersions: Object.fromEntries(conversionIds.map((id) => [id, selectedVersions[id]])) }),
    onSuccess: async () => {
      message.success('Duyệt hàng loạt chuyển đổi thành công.')
      setSelectedRowKeys([])
      setSelectedVersions({})
      await queryClient.invalidateQueries({ queryKey: ['conversions'] })
    },
    onError: (error) => message.error(errorMessage(error, 'Duyệt hàng loạt thất bại.')),
  })

  const campaignOptions = campaignsQuery.data?.items.map((campaign) => ({
    label: `${campaign.name} (${campaign.campaignCode})`,
    value: campaign.id,
  })) ?? []

  // Chụp đơn tại lúc mở quyết định để số tiền và row version luôn thuộc cùng bản dữ liệu.
  const openReviewModal = (conversion: ConversionView, action: ReviewAction) => {
    setReviewConversion(conversion)
    setReviewAction(action)
    reviewForm.resetFields()

    if (action === 'refund') reviewForm.setFieldValue('amount', conversion.orderAmount)
    if (action === 'adjustRevenue') reviewForm.setFieldValue('amount', conversion.commissionAmount)
    if (action === 'adjustSaleAmount') reviewForm.setFieldValue('amount', conversion.orderAmount)
  }

  // Gửi phiên bản của đơn đã xem để thay đổi từ người khác được báo xung đột thay vì bị ghi đè.
  const submitReview = (values: ReviewFormValue) => {
    if (!reviewConversion) return
    actionMutation.mutate({ id: reviewConversion.id, action: reviewAction, values, rowVersion: reviewConversion.rowVersion })
  }

  const actionButtons = (row: ConversionView) => (
    <Space wrap>
      {canRunAction(row.status, 'approve') && (
        <PermissionGuard permissions={['conversions.approve']}>
          <Button icon={<CheckCircleOutlined />} onClick={() => openReviewModal(row, 'approve')}>Duyệt</Button>
        </PermissionGuard>
      )}
      {canRunAction(row.status, 'reject') && (
        <PermissionGuard permissions={['conversions.reject']}>
          <Button danger icon={<CloseCircleOutlined />} onClick={() => openReviewModal(row, 'reject')}>Từ chối</Button>
        </PermissionGuard>
      )}
      {canRunAction(row.status, 'fraud') && (
        <PermissionGuard permissions={['conversions.mark-fraud']}>
          <Button danger icon={<WarningOutlined />} onClick={() => openReviewModal(row, 'fraud')}>Gian lận</Button>
        </PermissionGuard>
      )}
      {canRunAction(row.status, 'cancel') && (
        <PermissionGuard permissions={['conversions.cancel']}>
          <Button icon={<StopOutlined />} onClick={() => openReviewModal(row, 'cancel')}>Hủy</Button>
        </PermissionGuard>
      )}
      {canRunAction(row.status, 'refund') && (
        <PermissionGuard permissions={['conversions.refund']}>
          <Button icon={<UndoOutlined />} onClick={() => openReviewModal(row, 'refund')}>Hoàn tiền</Button>
        </PermissionGuard>
      )}
      {canRunAction(row.status, 'adjustRevenue') && (
        <PermissionGuard permissions={['conversions.adjust']}>
          <Button icon={<DollarOutlined />} onClick={() => openReviewModal(row, 'adjustRevenue')}>Sửa hoa hồng</Button>
        </PermissionGuard>
      )}
      {canRunAction(row.status, 'adjustSaleAmount') && (
        <PermissionGuard permissions={['conversions.adjust']}>
          <Button icon={<EditOutlined />} onClick={() => openReviewModal(row, 'adjustSaleAmount')}>Sửa giá trị đơn</Button>
        </PermissionGuard>
      )}
    </Space>
  )

  const columns: ColumnsType<ConversionView> = [
    {
      title: 'Đơn hàng',
      dataIndex: 'orderId',
      width: 220,
      render: (value: string, row) => (
        <Space direction="vertical" size={0}>
          <Typography.Text strong>{value}</Typography.Text>
          <Typography.Text type="secondary" copyable>{row.id}</Typography.Text>
        </Space>
      ),
    },
    { title: 'Mã chiến dịch', dataIndex: 'campaignId', ellipsis: true, width: 220 },
    {
      title: 'Giá trị đơn', dataIndex: 'orderAmount', align: 'right', width: 140,
      render: (value: number, row) => `${moneyFormatter.format(value)} ${row.currency}`,
    },
    {
      title: 'Hoa hồng', dataIndex: 'commissionAmount', align: 'right', width: 140,
      render: (value: number, row) => `${moneyFormatter.format(value)} ${row.currency}`,
    },
    {
      title: 'Đã hoàn', dataIndex: 'refundedAmount', align: 'right', width: 140,
      render: (value: number, row) => `${moneyFormatter.format(value)} ${row.currency}`,
    },
    {
      title: 'Gian lận', dataIndex: 'fraudScore', width: 130,
      render: (value: number) => <Progress percent={Math.round(value)} size="small" strokeColor={fraudColor(value)} />,
    },
    {
      title: 'Trạng thái', dataIndex: 'status', width: 170,
      render: (value: ConversionStatus) => <Tag color={statusColor[value]}>{displayLabel(conversionStatusLabels, value)}</Tag>,
    },
    {
      title: 'Thời gian', dataIndex: 'convertedAt', width: 170,
      render: (value: string) => new Date(value).toLocaleString('vi-VN'),
    },
    {
      title: 'Thao tác', key: 'actions', width: 480, fixed: 'right',
      render: (_value, row) => (
        <Space direction="vertical" size={6}>
          <Button icon={<EyeOutlined />} onClick={() => setDetailConversion(row)}>Xem chi tiết</Button>
          {actionButtons(row)}
        </Space>
      ),
    },
  ]

  const selectedPendingIds = selectedRowKeys.map(String).filter((id) =>
    conversionsQuery.data?.items.some((item) => item.id === id && item.status === 'Pending'))
  const showAmount = ['refund', 'adjustRevenue', 'adjustSaleAmount'].includes(reviewAction)

  return (
    <>
      <div className="dashboard-toolbar">
        <div>
          <h1 className="page-title">Kiểm duyệt chuyển đổi</h1>
          <p className="page-subtitle">Kiểm tra, duyệt, từ chối hoặc điều chỉnh giá trị chuyển đổi và xử lý các đơn hàng cần rà soát.</p>
        </div>
        <Space wrap>
          <Button icon={<ReloadOutlined />} onClick={() => conversionsQuery.refetch()} loading={conversionsQuery.isFetching}>Tải lại</Button>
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

      {conversionsQuery.isError && <QueryError onRetry={() => conversionsQuery.refetch()} />}
      <Card style={{ marginTop: 16 }}>
        <Space wrap>
          <Input
            allowClear
            placeholder="Tìm theo mã đơn hàng"
            prefix={<SearchOutlined />}
            value={search}
            style={{ width: 280 }}
            onChange={(event) => { setSearch(event.target.value); setPageIndex(1) }}
          />
          <Select
            allowClear
            placeholder="Trạng thái"
            value={status}
            options={statusOptions}
            style={{ width: 210 }}
            onChange={(value) => { setStatus(value); setPageIndex(1) }}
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
            onChange={(value) => { setCampaignId(value); setPageIndex(1) }}
          />
          <Button icon={<SearchOutlined />} onClick={() => conversionsQuery.refetch()}>Tìm</Button>
        </Space>
      </Card>

      <Card style={{ marginTop: 16 }}>
        <Table<ConversionView>
          rowKey="id"
          columns={columns}
          dataSource={conversionsQuery.data?.items ?? []}
          loading={conversionsQuery.isLoading || conversionsQuery.isFetching}
          onChange={(pagination: TablePaginationConfig) => {
            setPageIndex(pagination.current ?? 1)
            setPageSize(pagination.pageSize ?? 10)
          }}
          rowSelection={{
            selectedRowKeys,
            onChange: (keys, rows) => { setSelectedRowKeys(keys); setSelectedVersions(Object.fromEntries(rows.map((row) => [row.id, row.rowVersion]))) },
            getCheckboxProps: (record) => ({ disabled: record.status !== 'Pending' }),
          }}
          pagination={{
            current: conversionsQuery.data?.pageIndex ?? pageIndex,
            pageSize: conversionsQuery.data?.pageSize ?? pageSize,
            total: conversionsQuery.data?.totalItems ?? 0,
            showSizeChanger: true,
          }}
          scroll={{ x: 1900 }}
        />
      </Card>

      <Modal
        title={actionTitle[reviewAction]}
        open={Boolean(reviewConversion)}
        okText="Xác nhận"
        okButtonProps={{ danger: ['reject', 'fraud', 'cancel', 'refund'].includes(reviewAction) }}
        cancelText="Đóng"
        onCancel={closeReviewModal}
        onOk={() => reviewForm.submit()}
        confirmLoading={actionMutation.isPending}
        destroyOnHidden
      >
        <Form<ReviewFormValue> form={reviewForm} layout="vertical" onFinish={submitReview}>
          {reviewAction === 'approve' ? (
            <Form.Item label="Ghi chú" name="note">
              <Input.TextArea rows={3} placeholder="Ghi chú khi duyệt" maxLength={500} showCount />
            </Form.Item>
          ) : (
            <Form.Item label="Lý do" name="reason" rules={[{ required: true, whitespace: true, message: 'Nhập lý do xử lý' }]}>
              <Input.TextArea rows={3} placeholder="Lý do thay đổi chuyển đổi" maxLength={500} showCount />
            </Form.Item>
          )}
          {showAmount && (
            <Form.Item
              label={reviewAction === 'refund' ? 'Số tiền hoàn' : reviewAction === 'adjustRevenue' ? 'Hoa hồng mới' : 'Giá trị đơn hàng mới'}
              name="amount"
              rules={[{ required: true, message: 'Nhập số tiền' }]}
            >
              <InputNumber
                min={reviewAction === 'adjustRevenue' ? 0 : 0.01}
                max={reviewAction === 'refund' ? reviewConversion?.orderAmount : undefined}
                precision={2}
                style={{ width: '100%' }}
                addonAfter={reviewConversion?.currency}
              />
            </Form.Item>
          )}
        </Form>
      </Modal>

      <Modal
        title="Chi tiết chuyển đổi"
        open={Boolean(detailConversion)}
        onCancel={() => setDetailConversion(null)}
        footer={<Button onClick={() => setDetailConversion(null)}>Đóng</Button>}
        width={820}
      >
        {detailConversion && (
          <Descriptions bordered column={1} size="middle">
            <Descriptions.Item label="Mã đơn hàng">{detailConversion.orderId}</Descriptions.Item>
            <Descriptions.Item label="Mã chiến dịch">{detailConversion.campaignId}</Descriptions.Item>
            <Descriptions.Item label="Mã lượt nhấp">{detailConversion.clickId ?? 'Không có'}</Descriptions.Item>
            <Descriptions.Item label="Giá trị đơn hàng">{moneyFormatter.format(detailConversion.orderAmount)} {detailConversion.currency}</Descriptions.Item>
            <Descriptions.Item label="Hoa hồng">{moneyFormatter.format(detailConversion.commissionAmount)} {detailConversion.currency}</Descriptions.Item>
            <Descriptions.Item label="Tổng tiền đã hoàn">{moneyFormatter.format(detailConversion.refundedAmount)} {detailConversion.currency}</Descriptions.Item>
            <Descriptions.Item label="Điểm gian lận">
              <Space>
                <SafetyCertificateOutlined style={{ color: fraudColor(detailConversion.fraudScore) }} />
                <InputNumber value={detailConversion.fraudScore} readOnly controls={false} />
              </Space>
            </Descriptions.Item>
            <Descriptions.Item label="Trạng thái">
              <Tag color={statusColor[detailConversion.status]}>{displayLabel(conversionStatusLabels, detailConversion.status)}</Tag>
            </Descriptions.Item>
            <Descriptions.Item label="Lý do thay đổi gần nhất">{detailConversion.lastChangeReason ?? '-'}</Descriptions.Item>
            <Descriptions.Item label="Thời gian review">
              {detailConversion.reviewedAt ? new Date(detailConversion.reviewedAt).toLocaleString('vi-VN') : '-'}
            </Descriptions.Item>
            <Descriptions.Item label="Hàng hóa">
              {detailConversion.items?.length ? (
                <Table
                  rowKey="id"
                  size="small"
                  pagination={false}
                  dataSource={detailConversion.items}
                  columns={[
                    { title: 'Mã hàng', dataIndex: 'sku' },
                    { title: 'Sản phẩm', dataIndex: 'productName' },
                    { title: 'Số lượng', dataIndex: 'quantity', align: 'right' },
                    { title: 'Đơn giá', dataIndex: 'unitPrice', align: 'right', render: (value: number) => moneyFormatter.format(value) },
                    { title: 'Giảm giá', dataIndex: 'discountAmount', align: 'right', render: (value: number) => moneyFormatter.format(value) },
                    { title: 'Thành tiền', dataIndex: 'lineAmount', align: 'right', render: (value: number) => moneyFormatter.format(value) },
                  ]}
                />
              ) : detailConversion.productName ? `${detailConversion.productName} (${detailConversion.productSku ?? '-'})` : 'Không có'}
            </Descriptions.Item>
          </Descriptions>
        )}
      </Modal>
    </>
  )
}
