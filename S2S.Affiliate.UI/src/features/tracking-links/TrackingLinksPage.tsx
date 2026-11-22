import { QueryError } from '../../shared/components/QueryError'
import { errorMessage } from '../../shared/utils/errors'
import {
  CopyOutlined,
  EditOutlined,
  LinkOutlined,
  PlusOutlined,
  ReloadOutlined,
  SearchOutlined,
  StopOutlined,
} from '@ant-design/icons'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { App, Button, Card, Form, Input, Modal, Popconfirm, Select, Space, Table, Tag, Typography } from 'antd'
import type { ColumnsType, TablePaginationConfig } from 'antd/es/table'
import { useMemo, useState } from 'react'

import { campaignsApi } from '../../api/campaignsApi'
import {
  trackingLinksApi,
  type CreateTrackingLinkRequest,
  type TrackingLinkStatus,
  type TrackingLinkView,
  type UpdateTrackingLinkRequest,
} from '../../api/trackingLinksApi'
import { PermissionGuard } from '../../auth/PermissionGuard'
import { displayLabel, trackingLinkStatusLabels } from '../../shared/constants/displayLabels'
import type { QueryFilter } from '../../shared/types/api'

type TrackingLinkFormValue = {
  campaignId: string
  source?: string
  subId?: string
  status: TrackingLinkStatus
}

const statusOptions: Array<{ label: string; value: TrackingLinkStatus }> = [
  { label: 'Đang hoạt động', value: 'Active' },
  { label: 'Đã tắt', value: 'Disabled' },
]

const statusColor: Record<TrackingLinkStatus, string> = {
  Active: 'green',
  Disabled: 'red',
}

// Giữ nguồn, SubId và phiên bản cùng bản link đang sửa để không làm mất thông tin phân nhóm.
export function TrackingLinksPage() {
  const [form] = Form.useForm<TrackingLinkFormValue>()
  const { message } = App.useApp()
  const queryClient = useQueryClient()
  const [search, setSearch] = useState('')
  const [pageIndex, setPageIndex] = useState(1)
  const [pageSize, setPageSize] = useState(10)
  const [editingLink, setEditingLink] = useState<TrackingLinkView | null>(null)
  const [isModalOpen, setIsModalOpen] = useState(false)

  const filter = useMemo<QueryFilter>(
    () => ({
      pageIndex,
      pageSize,
      search: search.trim() || undefined,
      sorts: [{ field: 'createdAt', direction: 'Desc' }],
    }),
    [pageIndex, pageSize, search],
  )

  const trackingLinksQuery = useQuery({
    queryKey: ['tracking-links', filter],
    queryFn: () => trackingLinksApi.search(filter),
  })

  const campaignsQuery = useQuery({
    queryKey: ['campaign-options'],
    queryFn: () =>
      campaignsApi.search({
        pageIndex: 1,
        pageSize: 100,
        conditions: [{ field: 'status', operator: 'Equal', value: 'Active' }],
        sorts: [{ field: 'name', direction: 'Asc' }],
      }),
  })

  const invalidateTrackingLinks = () => queryClient.invalidateQueries({ queryKey: ['tracking-links'] })

  const createMutation = useMutation({
    mutationFn: (request: CreateTrackingLinkRequest) => trackingLinksApi.create(request),
    onSuccess: async () => {
      message.success('Tạo liên kết theo dõi thành công.')
      closeModal()
      await invalidateTrackingLinks()
    },
    onError: (error) => message.error(errorMessage(error, 'Tạo liên kết theo dõi thất bại.')),
  })

  const updateMutation = useMutation({
    mutationFn: ({ id, request }: { id: string; request: UpdateTrackingLinkRequest }) =>
      trackingLinksApi.update(id, request),
    onSuccess: async () => {
      message.success('Cập nhật liên kết theo dõi thành công.')
      closeModal()
      await invalidateTrackingLinks()
    },
    onError: (error) => message.error(errorMessage(error, 'Cập nhật liên kết theo dõi thất bại.')),
  })

  const disableMutation = useMutation({
    mutationFn: (row: TrackingLinkView) => trackingLinksApi.disable(row.id, row.rowVersion),
    onSuccess: async () => {
      message.success('Tắt liên kết theo dõi thành công.')
      await invalidateTrackingLinks()
    },
    onError: (error) => message.error(errorMessage(error, 'Tắt liên kết theo dõi thất bại.')),
  })

  const campaignOptions =
    campaignsQuery.data?.items.map((campaign) => ({
      label: `${campaign.name} (${campaign.campaignCode})`,
      value: campaign.id,
    })) ?? []

  const openCreateModal = () => {
    setEditingLink(null)
    form.setFieldsValue({
      status: 'Active',
    })
    setIsModalOpen(true)
  }

  const openEditModal = (link: TrackingLinkView) => {
    setEditingLink(link)
    form.setFieldsValue({
      campaignId: link.campaignId,
      source: link.source ?? undefined,
      subId: link.subId ?? undefined,
      status: link.status,
    })
    setIsModalOpen(true)
  }

  const closeModal = () => {
    setIsModalOpen(false)
    setEditingLink(null)
    form.resetFields()
  }

  const submitForm = (values: TrackingLinkFormValue) => {
    if (editingLink) {
      updateMutation.mutate({
        id: editingLink.id,
        request: {
          rowVersion: editingLink.rowVersion,
          source: values.source || null,
          subId: values.subId || null,
          status: values.status,
        },
      })
      return
    }

    createMutation.mutate({
      campaignId: values.campaignId,
      source: values.source || null,
      subId: values.subId || null,
    })
  }

  const copyText = async (value: string, label: string) => {
    await navigator.clipboard.writeText(value)
    message.success(`Đã sao chép ${label}.`)
  }

  const columns: ColumnsType<TrackingLinkView> = [
    {
      title: 'Mã theo dõi',
      dataIndex: 'trackingCode',
      render: (value: string, row) => (
        <Space direction="vertical" size={0}>
          <Typography.Text strong>{value}</Typography.Text>
          <Typography.Text type="secondary">{row.source || 'Không có nguồn'}</Typography.Text>
        </Space>
      ),
    },
    {
      title: 'URL',
      dataIndex: 'url',
      ellipsis: true,
      width: 360,
      render: (value: string) => (
        <Space.Compact style={{ width: '100%' }}>
          <Input value={value} readOnly />
          <Button aria-label="Sao chép liên kết theo dõi" icon={<CopyOutlined />} onClick={() => copyText(value, 'liên kết theo dõi')} />
        </Space.Compact>
      ),
    },
    {
      title: 'Mã chiến dịch',
      dataIndex: 'campaignId',
      width: 260,
      ellipsis: true,
    },
    {
      title: 'Trạng thái',
      dataIndex: 'status',
      width: 120,
      render: (value: TrackingLinkStatus) => <Tag color={statusColor[value]}>{displayLabel(trackingLinkStatusLabels, value)}</Tag>,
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
      width: 220,
      render: (_value, row) => (
        <Space wrap>
          <PermissionGuard permissions={['tracking-links.update']}>
            <Button icon={<EditOutlined />} onClick={() => openEditModal(row)}>
              Sửa
            </Button>
          </PermissionGuard>
          <PermissionGuard permissions={['tracking-links.disable']}>
            {row.status !== 'Disabled' ? (
              <Popconfirm
                title="Tắt liên kết theo dõi?"
                okText="Đồng ý"
                cancelText="Hủy"
                onConfirm={() => disableMutation.mutate(row)}
              >
                <Button danger icon={<StopOutlined />} loading={disableMutation.isPending}>
                  Tắt
                </Button>
              </Popconfirm>
            ) : null}
          </PermissionGuard>
        </Space>
      ),
    },
  ]

  const handleTableChange = (pagination: TablePaginationConfig) => {
    setPageIndex(pagination.current ?? 1)
    setPageSize(pagination.pageSize ?? 10)
  }

  const isSaving = createMutation.isPending || updateMutation.isPending

  return (
    <>
      <div className="dashboard-toolbar">
        <div>
          <h1 className="page-title">Quản lý liên kết theo dõi</h1>
          <p className="page-subtitle">Nhà phân phối tạo liên kết theo dõi, sao chép URL và tắt liên kết khi không còn sử dụng.</p>
        </div>
        <Space wrap>
          <Button
            icon={<ReloadOutlined />}
            onClick={() => trackingLinksQuery.refetch()}
            loading={trackingLinksQuery.isFetching}
          >
            Tải lại
          </Button>
          <PermissionGuard permissions={['tracking-links.create']}>
            <Button type="primary" icon={<PlusOutlined />} onClick={openCreateModal}>
              Tạo liên kết
            </Button>
          </PermissionGuard>
        </Space>
      </div>

      {trackingLinksQuery.isError && <QueryError onRetry={() => trackingLinksQuery.refetch()} />}
      <Card style={{ marginTop: 16 }}>
        <Space.Compact style={{ width: '100%', maxWidth: 560 }}>
          <Input
            allowClear
            placeholder="Tìm theo mã theo dõi, nguồn hoặc chiến dịch"
            prefix={<SearchOutlined />}
            value={search}
            onChange={(event) => {
              setSearch(event.target.value)
              setPageIndex(1)
            }}
          />
          <Button icon={<SearchOutlined />} onClick={() => trackingLinksQuery.refetch()}>
            Tìm
          </Button>
        </Space.Compact>
      </Card>

      <Card style={{ marginTop: 16 }}>
        <Table<TrackingLinkView>
          rowKey="id"
          columns={columns}
          dataSource={trackingLinksQuery.data?.items ?? []}
          loading={trackingLinksQuery.isLoading || trackingLinksQuery.isFetching}
          onChange={handleTableChange}
          pagination={{
            current: trackingLinksQuery.data?.pageIndex ?? pageIndex,
            pageSize: trackingLinksQuery.data?.pageSize ?? pageSize,
            total: trackingLinksQuery.data?.totalItems ?? 0,
            showSizeChanger: true,
          }}
          scroll={{ x: 1200 }}
        />
      </Card>

      <Modal
        title={
          <Space>
            <LinkOutlined />
            {editingLink ? 'Cập nhật liên kết theo dõi' : 'Tạo liên kết theo dõi'}
          </Space>
        }
        open={isModalOpen}
        okText={editingLink ? 'Lưu thay đổi' : 'Tạo liên kết'}
        cancelText="Hủy"
        onCancel={closeModal}
        onOk={() => form.submit()}
        confirmLoading={isSaving}
        destroyOnHidden
      >
        <Form<TrackingLinkFormValue> form={form} layout="vertical" onFinish={submitForm}>
          <Form.Item label="Chiến dịch" name="campaignId" rules={[{ required: true, message: 'Chọn chiến dịch' }]}>
            <Select
              showSearch
              disabled={Boolean(editingLink)}
              loading={campaignsQuery.isLoading}
              options={campaignOptions}
              optionFilterProp="label"
              placeholder="Chọn chiến dịch đang chạy"
            />
          </Form.Item>

          <Form.Item label="Nguồn" name="source">
            <Input placeholder="facebook, google, zalo..." />
          </Form.Item>

          <Form.Item label="Mã phân nhóm" name="subId" extra="Dùng để phân biệt nhóm quảng cáo hoặc người giới thiệu.">
            <Input placeholder="adset-01, creator-02..." />
          </Form.Item>

          {editingLink ? (
          <Form.Item label="Trạng thái" name="status" rules={[{ required: true, message: 'Chọn trạng thái' }]}>
              <Select options={statusOptions} />
            </Form.Item>
          ) : null}
        </Form>
      </Modal>
    </>
  )
}
