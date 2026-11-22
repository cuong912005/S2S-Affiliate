import { QueryError } from '../../shared/components/QueryError'
import { errorMessage } from '../../shared/utils/errors'
import {
  CheckCircleOutlined,
  CopyOutlined,
  EditOutlined,
  KeyOutlined,
  PauseCircleOutlined,
  PlusOutlined,
  ReloadOutlined,
  SearchOutlined,
  SettingOutlined,
  StopOutlined,
} from '@ant-design/icons'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import {
  App,
  Button,
  Card,
  DatePicker,
  Form,
  Input,
  InputNumber,
  Modal,
  Popconfirm,
  Select,
  Space,
  Table,
  Tag,
  Typography,
} from 'antd'
import type { ColumnsType, TablePaginationConfig } from 'antd/es/table'
import dayjs, { type Dayjs } from 'dayjs'
import { useMemo, useState } from 'react'

import {
  campaignsApi,
  type CampaignStatus,
  type CampaignView,
  type CommissionType,
  type CreateCampaignRequest,
  type RotatePostbackCredentialResponse,
  type UpdateCampaignRequest,
  type UpdateCommissionRequest,
} from '../../api/campaignsApi'
import { PermissionGuard } from '../../auth/PermissionGuard'
import { useAuth } from '../../auth/useAuth'
import { CampaignParticipationPanel } from './CampaignParticipationPanel'
import { campaignStatusLabels, displayLabel } from '../../shared/constants/displayLabels'
import type { QueryFilter } from '../../shared/types/api'

type CampaignFormValue = {
  name: string
  landingUrl: string
  dateRange: [Dayjs, Dayjs | null]
  commissionType: CommissionType
  commissionValue: number
}

type CommissionFormValue = {
  commissionType: CommissionType
  commissionValue: number
}

type CampaignAction = 'activate' | 'pause' | 'end'

const commissionTypeOptions: Array<{ label: string; value: CommissionType }> = [
  { label: 'Phần trăm', value: 'Percent' },
  { label: 'Số tiền cố định', value: 'FixedAmount' },
]

const statusColor: Record<CampaignStatus, string> = {
  Draft: 'default',
  Active: 'green',
  Paused: 'orange',
  Ended: 'red',
}

const moneyFormatter = new Intl.NumberFormat('vi-VN', {
  maximumFractionDigits: 0,
})

function toCampaignRequest(values: CampaignFormValue): Omit<UpdateCampaignRequest, 'rowVersion'> {
  return {
    name: values.name,
    landingUrl: values.landingUrl,
    startDate: values.dateRange[0].format('YYYY-MM-DD'),
    endDate: values.dateRange[1]?.format('YYYY-MM-DD') ?? null,
  }
}

function formatCommission(type: CommissionType, value: number) {
  return type === 'Percent' ? `${value}%` : moneyFormatter.format(value)
}

export function CampaignsPage() {
  const { currentUser } = useAuth()
  const [participationCampaign, setParticipationCampaign] = useState<CampaignView | null>(null)
  const [participationOpen, setParticipationOpen] = useState(false)
  const [campaignForm] = Form.useForm<CampaignFormValue>()
  const [commissionForm] = Form.useForm<CommissionFormValue>()
  const { message } = App.useApp()
  const queryClient = useQueryClient()
  const [search, setSearch] = useState('')
  const [pageIndex, setPageIndex] = useState(1)
  const [pageSize, setPageSize] = useState(10)
  const [editingCampaign, setEditingCampaign] = useState<CampaignView | null>(null)
  const [commissionCampaign, setCommissionCampaign] = useState<CampaignView | null>(null)
  const [credential, setCredential] = useState<RotatePostbackCredentialResponse | null>(null)
  const [isCampaignModalOpen, setIsCampaignModalOpen] = useState(false)
  const [isCommissionModalOpen, setIsCommissionModalOpen] = useState(false)
  const [isCredentialModalOpen, setIsCredentialModalOpen] = useState(false)

  const filter = useMemo<QueryFilter>(
    () => ({
      pageIndex,
      pageSize,
      search: search.trim() || undefined,
      sorts: [{ field: 'createdAt', direction: 'Desc' }],
    }),
    [pageIndex, pageSize, search],
  )

  const campaignsQuery = useQuery({
    queryKey: ['campaigns', filter],
    queryFn: () => campaignsApi.search(filter),
  })

  const invalidateCampaigns = () => queryClient.invalidateQueries({ queryKey: ['campaigns'] })

  const createMutation = useMutation({
    mutationFn: (request: CreateCampaignRequest) => campaignsApi.create(request),
    onSuccess: async () => {
      message.success('Tạo chiến dịch thành công.')
      closeCampaignModal()
      await invalidateCampaigns()
    },
    onError: (error) => message.error(errorMessage(error, 'Tạo chiến dịch thất bại.')),
  })

  const updateMutation = useMutation({
    mutationFn: ({ id, request }: { id: string; request: UpdateCampaignRequest }) => campaignsApi.update(id, request),
    onSuccess: async () => {
      message.success('Cập nhật chiến dịch thành công.')
      closeCampaignModal()
      await invalidateCampaigns()
    },
    onError: (error) => message.error(errorMessage(error, 'Cập nhật chiến dịch thất bại.')),
  })

  const statusMutation = useMutation({
    mutationFn: ({ id, action, rowVersion }: { id: string; action: CampaignAction; rowVersion: string }) => {
      if (action === 'activate') {
        return campaignsApi.activate(id, rowVersion)
      }

      if (action === 'pause') {
        return campaignsApi.pause(id, rowVersion)
      }

      return campaignsApi.end(id, rowVersion)
    },
    onSuccess: async (_data, variables) => {
      const text = variables.action === 'activate' ? 'Kích hoạt' : variables.action === 'pause' ? 'Tạm dừng' : 'Kết thúc'
      message.success(`${text} chiến dịch thành công.`)
      await invalidateCampaigns()
    },
    onError: (error) => message.error(errorMessage(error, 'Đổi trạng thái chiến dịch thất bại.')),
  })

  const commissionMutation = useMutation({
    mutationFn: ({ id, request }: { id: string; request: UpdateCommissionRequest }) =>
      campaignsApi.updateCommission(id, request),
    onSuccess: async () => {
      message.success('Cập nhật hoa hồng thành công.')
      closeCommissionModal()
      await invalidateCampaigns()
    },
    onError: (error) => message.error(errorMessage(error, 'Cập nhật hoa hồng thất bại.')),
  })

  const rotateMutation = useMutation({
    mutationFn: (row: CampaignView) => campaignsApi.rotatePostbackCredential(row.id, row.rowVersion),
    onSuccess: async (result) => {
      await invalidateCampaigns()
      setCredential(result)
      setIsCredentialModalOpen(true)
      message.success('Tạo lại thông tin kết nối chuyển đổi thành công.')
    },
    onError: (error) => message.error(errorMessage(error, 'Tạo lại thông tin kết nối chuyển đổi thất bại.')),
  })

  const openCreateModal = () => {
    setEditingCampaign(null)
    campaignForm.setFieldsValue({
      commissionType: 'Percent',
      commissionValue: 10,
      dateRange: [dayjs(), null],
    })
    setIsCampaignModalOpen(true)
  }

  // Chụp dữ liệu cùng phiên bản lúc mở form để lần refetch danh sách không nâng phiên bản của nội dung cũ.
  const openEditModal = (campaign: CampaignView) => {
    setEditingCampaign(campaign)
    campaignForm.setFieldsValue({
      name: campaign.name,
      landingUrl: campaign.landingUrl,
      dateRange: [dayjs(campaign.startDate), campaign.endDate ? dayjs(campaign.endDate) : null],
      commissionType: campaign.commissionType,
      commissionValue: campaign.commissionValue,
    })
    setIsCampaignModalOpen(true)
  }

  const closeCampaignModal = () => {
    setIsCampaignModalOpen(false)
    setEditingCampaign(null)
    campaignForm.resetFields()
  }

  const openCommissionModal = (campaign: CampaignView) => {
    setCommissionCampaign(campaign)
    commissionForm.setFieldsValue({
      commissionType: campaign.commissionType,
      commissionValue: campaign.commissionValue,
    })
    setIsCommissionModalOpen(true)
  }

  const closeCommissionModal = () => {
    setIsCommissionModalOpen(false)
    setCommissionCampaign(null)
    commissionForm.resetFields()
  }

  const submitCampaign = (values: CampaignFormValue) => {
    const baseRequest = toCampaignRequest(values)

    if (editingCampaign) {
      updateMutation.mutate({
        id: editingCampaign.id,
        request: { ...baseRequest, rowVersion: editingCampaign.rowVersion },
      })
      return
    }

    createMutation.mutate({
      ...baseRequest,
      commissionType: values.commissionType,
      commissionValue: values.commissionValue,
    })
  }

  // Hoa hồng dùng phiên bản riêng của form đang sửa để xung đột không bị che bởi cache mới.
  const submitCommission = (values: CommissionFormValue) => {
    if (!commissionCampaign) {
      return
    }

    commissionMutation.mutate({
      id: commissionCampaign.id,
      request: { ...values, rowVersion: commissionCampaign.rowVersion },
    })
  }

  const copyText = async (value: string, label: string) => {
    await navigator.clipboard.writeText(value)
    message.success(`Đã sao chép ${label}.`)
  }

  const columns: ColumnsType<CampaignView> = [
    {
      title: 'Chiến dịch',
      dataIndex: 'name',
      render: (value: string, row) => (
        <Space direction="vertical" size={0}>
          <Typography.Text strong>{value}</Typography.Text>
          <Typography.Text type="secondary">{row.campaignCode}</Typography.Text>
        </Space>
      ),
    },
    {
      title: 'Trang đích',
      dataIndex: 'landingUrl',
      width: 260,
      ellipsis: true,
      render: (value: string) => (
        <Typography.Link href={value} target="_blank" rel="noreferrer">
          {value}
        </Typography.Link>
      ),
    },
    {
      title: 'Trạng thái',
      dataIndex: 'status',
      width: 120,
      render: (value: CampaignStatus) => <Tag color={statusColor[value]}>{displayLabel(campaignStatusLabels, value)}</Tag>,
    },
    {
      title: 'Hoa hồng',
      key: 'commission',
      width: 140,
      render: (_value, row) => formatCommission(row.commissionType, row.commissionValue),
    },
    {
      title: 'Thời gian',
      key: 'period',
      width: 210,
      render: (_value, row) => (
        <Space direction="vertical" size={0}>
          <Typography.Text>{dayjs(row.startDate).format('DD/MM/YYYY')}</Typography.Text>
          <Typography.Text type="secondary">{row.endDate ? dayjs(row.endDate).format('DD/MM/YYYY') : 'Không giới hạn'}</Typography.Text>
        </Space>
      ),
    },
    {
      title: 'Thao tác',
      key: 'actions',
      width: 360,
      render: (_value, row) => (
        <Space wrap>
          <PermissionGuard permissions={['campaign-applications.read-own', 'campaign-memberships.read']}>
            <Button onClick={() => { setParticipationCampaign(row); setParticipationOpen(true) }}>Tham gia & đối tác</Button>
          </PermissionGuard>
          <PermissionGuard permissions={['campaigns.update']}>
            <Button icon={<EditOutlined />} onClick={() => openEditModal(row)}>
              Sửa
            </Button>
          </PermissionGuard>
          <PermissionGuard permissions={['campaigns.configure-commission']}>
            <Button icon={<SettingOutlined />} onClick={() => openCommissionModal(row)}>
              Hoa hồng
            </Button>
          </PermissionGuard>
          <PermissionGuard permissions={['campaigns.change-status']}>
            {row.status !== 'Active' ? (
              <Button
                icon={<CheckCircleOutlined />}
                onClick={() => statusMutation.mutate({ id: row.id, action: 'activate', rowVersion: row.rowVersion })}
                loading={statusMutation.isPending}
              >
                Kích hoạt
              </Button>
            ) : null}
            {row.status === 'Active' ? (
              <Button
                icon={<PauseCircleOutlined />}
                onClick={() => statusMutation.mutate({ id: row.id, action: 'pause', rowVersion: row.rowVersion })}
                loading={statusMutation.isPending}
              >
                Tạm dừng
              </Button>
            ) : null}
            {row.status !== 'Ended' ? (
              <Popconfirm
                title="Kết thúc chiến dịch?"
                okText="Đồng ý"
                cancelText="Hủy"
                onConfirm={() => statusMutation.mutate({ id: row.id, action: 'end', rowVersion: row.rowVersion })}
              >
                <Button danger icon={<StopOutlined />} loading={statusMutation.isPending}>
                  Kết thúc
                </Button>
              </Popconfirm>
            ) : null}
          </PermissionGuard>
          <PermissionGuard permissions={['campaigns.update']}>
            <Button icon={<KeyOutlined />} onClick={() => rotateMutation.mutate(row)} loading={rotateMutation.isPending}>
              Kết nối chuyển đổi
            </Button>
          </PermissionGuard>
        </Space>
      ),
    },
  ]

  const handleTableChange = (pagination: TablePaginationConfig) => {
    setPageIndex(pagination.current ?? 1)
    setPageSize(pagination.pageSize ?? 10)
  }

  const isSavingCampaign = createMutation.isPending || updateMutation.isPending

  return (
    <>
      <div className="dashboard-toolbar">
        <div>
          <h1 className="page-title">Quản lý chiến dịch</h1>
          <p className="page-subtitle">
            Tạo và quản lý chiến dịch, trang đích, hoa hồng và kết nối ghi nhận chuyển đổi.
          </p>
        </div>
        <Space wrap>
          <PermissionGuard permissions={['campaign-applications.read-own', 'campaign-applications.review']}>
            <Button onClick={() => { setParticipationCampaign(null); setParticipationOpen(true) }}>{currentUser?.role === 'Publisher' ? 'Đơn đăng ký của tôi' : 'Đơn đăng ký tham gia'}</Button>
          </PermissionGuard>
          <Button icon={<ReloadOutlined />} onClick={() => campaignsQuery.refetch()} loading={campaignsQuery.isFetching}>
            Tải lại
          </Button>
          <PermissionGuard permissions={['campaigns.create']}>
            <Button type="primary" icon={<PlusOutlined />} onClick={openCreateModal}>
              Tạo chiến dịch
            </Button>
          </PermissionGuard>
        </Space>
      </div>

      {campaignsQuery.isError && <QueryError onRetry={() => campaignsQuery.refetch()} />}
      <Card style={{ marginTop: 16 }}>
        <Space.Compact style={{ width: '100%', maxWidth: 560 }}>
          <Input
            allowClear
            placeholder="Tìm theo tên chiến dịch hoặc mã chiến dịch"
            prefix={<SearchOutlined />}
            value={search}
            onChange={(event) => {
              setSearch(event.target.value)
              setPageIndex(1)
            }}
          />
          <Button icon={<SearchOutlined />} onClick={() => campaignsQuery.refetch()}>
            Tìm
          </Button>
        </Space.Compact>
      </Card>

      <Card style={{ marginTop: 16 }}>
        <Table<CampaignView>
          rowKey="id"
          columns={columns}
          dataSource={campaignsQuery.data?.items ?? []}
          loading={campaignsQuery.isLoading || campaignsQuery.isFetching}
          onChange={handleTableChange}
          pagination={{
            current: campaignsQuery.data?.pageIndex ?? pageIndex,
            pageSize: campaignsQuery.data?.pageSize ?? pageSize,
            total: campaignsQuery.data?.totalItems ?? 0,
            showSizeChanger: true,
          }}
          scroll={{ x: 1250 }}
        />
      </Card>

      {participationOpen && <CampaignParticipationPanel campaign={participationCampaign} onClose={() => setParticipationOpen(false)} />}

      <Modal
        title={editingCampaign ? 'Cập nhật chiến dịch' : 'Tạo chiến dịch'}
        open={isCampaignModalOpen}
        okText={editingCampaign ? 'Lưu thay đổi' : 'Tạo chiến dịch'}
        cancelText="Hủy"
        onCancel={closeCampaignModal}
        onOk={() => campaignForm.submit()}
        confirmLoading={isSavingCampaign}
        destroyOnHidden
        width={680}
      >
        <Form<CampaignFormValue> form={campaignForm} layout="vertical" onFinish={submitCampaign}>
          <Form.Item label="Tên chiến dịch" name="name" rules={[{ required: true, message: 'Nhập tên chiến dịch' }]}>
            <Input />
          </Form.Item>

          <Form.Item
            label="Trang đích"
            name="landingUrl"
            rules={[
              { required: true, message: 'Nhập địa chỉ trang đích' },
              { type: 'url', message: 'Địa chỉ trang đích không hợp lệ' },
            ]}
          >
            <Input placeholder="https://shop.example.com/summer" />
          </Form.Item>

          <Form.Item label="Thời gian chạy" name="dateRange" rules={[{ required: true, message: 'Chọn thời gian' }]}>
            <DatePicker.RangePicker format="DD/MM/YYYY" allowEmpty={[false, true]} style={{ width: '100%' }} />
          </Form.Item>

          {!editingCampaign ? (
            <Space.Compact block>
              <Form.Item
                label="Loại hoa hồng"
                name="commissionType"
                rules={[{ required: true, message: 'Chọn loại hoa hồng' }]}
                style={{ width: '50%' }}
              >
                <Select options={commissionTypeOptions} />
              </Form.Item>
              <Form.Item
                label="Giá trị hoa hồng"
                name="commissionValue"
                rules={[{ required: true, message: 'Nhập giá trị hoa hồng' }]}
                style={{ width: '50%' }}
              >
                <InputNumber min={0} style={{ width: '100%' }} />
              </Form.Item>
            </Space.Compact>
          ) : null}
        </Form>
      </Modal>

      <Modal
        title="Cập nhật hoa hồng"
        open={isCommissionModalOpen}
        okText="Lưu hoa hồng"
        cancelText="Hủy"
        onCancel={closeCommissionModal}
        onOk={() => commissionForm.submit()}
        confirmLoading={commissionMutation.isPending}
        destroyOnHidden
      >
        <Form<CommissionFormValue> form={commissionForm} layout="vertical" onFinish={submitCommission}>
          <Form.Item
            label="Loại hoa hồng"
            name="commissionType"
            rules={[{ required: true, message: 'Chọn loại hoa hồng' }]}
          >
            <Select options={commissionTypeOptions} />
          </Form.Item>
          <Form.Item
            label="Giá trị hoa hồng"
            name="commissionValue"
            rules={[{ required: true, message: 'Nhập giá trị hoa hồng' }]}
          >
            <InputNumber min={0} style={{ width: '100%' }} />
          </Form.Item>
        </Form>
      </Modal>

      <Modal
        title="Thông tin kết nối chuyển đổi"
        open={isCredentialModalOpen}
        okText="Đã lưu"
        cancelButtonProps={{ style: { display: 'none' } }}
        onOk={() => setIsCredentialModalOpen(false)}
        onCancel={() => setIsCredentialModalOpen(false)}
      >
        {credential ? (
          <Space direction="vertical" style={{ width: '100%' }}>
            <Typography.Text type="secondary">
              Thông tin này chỉ hiển thị sau khi tạo lại. Hãy lưu để cấu hình kết nối ghi nhận chuyển đổi trên máy chủ của nhà quảng cáo.
            </Typography.Text>
            <Input
              addonBefore="Mã chiến dịch"
              value={credential.campaignCode}
              readOnly
              suffix={<CopyOutlined onClick={() => copyText(credential.campaignCode, 'mã chiến dịch')} />}
            />
            <Input
              addonBefore="Khóa API"
              value={credential.apiKey}
              readOnly
              suffix={<CopyOutlined onClick={() => copyText(credential.apiKey, 'khóa API')} />}
            />
            <Input.Password
              addonBefore="Khóa bí mật"
              value={credential.secret}
              readOnly
              visibilityToggle
              suffix={<CopyOutlined onClick={() => copyText(credential.secret, 'khóa bí mật')} />}
            />
            <Typography.Text type="secondary">Tạo lại lúc: {new Date(credential.rotatedAt).toLocaleString('vi-VN')}</Typography.Text>
          </Space>
        ) : null}
      </Modal>
    </>
  )
}
