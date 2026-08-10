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

function toCampaignRequest(values: CampaignFormValue): CreateCampaignRequest | UpdateCampaignRequest {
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
    onError: (error) => message.error(error instanceof Error ? error.message : 'Tạo chiến dịch thất bại.'),
  })

  const updateMutation = useMutation({
    mutationFn: ({ id, request }: { id: string; request: UpdateCampaignRequest }) => campaignsApi.update(id, request),
    onSuccess: async () => {
      message.success('Cập nhật chiến dịch thành công.')
      closeCampaignModal()
      await invalidateCampaigns()
    },
    onError: (error) => message.error(error instanceof Error ? error.message : 'Cập nhật chiến dịch thất bại.'),
  })

  const statusMutation = useMutation({
    mutationFn: ({ id, action }: { id: string; action: CampaignAction }) => {
      if (action === 'activate') {
        return campaignsApi.activate(id)
      }

      if (action === 'pause') {
        return campaignsApi.pause(id)
      }

      return campaignsApi.end(id)
    },
    onSuccess: async (_data, variables) => {
      const text = variables.action === 'activate' ? 'Kích hoạt' : variables.action === 'pause' ? 'Tạm dừng' : 'Kết thúc'
      message.success(`${text} chiến dịch thành công.`)
      await invalidateCampaigns()
    },
    onError: (error) => message.error(error instanceof Error ? error.message : 'Đổi trạng thái chiến dịch thất bại.'),
  })

  const commissionMutation = useMutation({
    mutationFn: ({ id, request }: { id: string; request: UpdateCommissionRequest }) =>
      campaignsApi.updateCommission(id, request),
    onSuccess: async () => {
      message.success('Cập nhật hoa hồng thành công.')
      closeCommissionModal()
      await invalidateCampaigns()
    },
    onError: (error) => message.error(error instanceof Error ? error.message : 'Cập nhật hoa hồng thất bại.'),
  })

  const rotateMutation = useMutation({
    mutationFn: (id: string) => campaignsApi.rotatePostbackCredential(id),
    onSuccess: (result) => {
      setCredential(result)
      setIsCredentialModalOpen(true)
      message.success('Tạo lại thông tin postback thành công.')
    },
    onError: (error) => message.error(error instanceof Error ? error.message : 'Tạo lại thông tin postback thất bại.'),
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
        request: baseRequest,
      })
      return
    }

    createMutation.mutate({
      ...baseRequest,
      commissionType: values.commissionType,
      commissionValue: values.commissionValue,
    })
  }

  const submitCommission = (values: CommissionFormValue) => {
    if (!commissionCampaign) {
      return
    }

    commissionMutation.mutate({
      id: commissionCampaign.id,
      request: values,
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
      title: 'Landing URL',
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
          <Typography.Text>{row.startDate}</Typography.Text>
          <Typography.Text type="secondary">{row.endDate ?? 'Không giới hạn'}</Typography.Text>
        </Space>
      ),
    },
    {
      title: 'Thao tác',
      key: 'actions',
      width: 360,
      render: (_value, row) => (
        <Space wrap>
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
                onClick={() => statusMutation.mutate({ id: row.id, action: 'activate' })}
                loading={statusMutation.isPending}
              >
                Kích hoạt
              </Button>
            ) : null}
            {row.status === 'Active' ? (
              <Button
                icon={<PauseCircleOutlined />}
                onClick={() => statusMutation.mutate({ id: row.id, action: 'pause' })}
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
                onConfirm={() => statusMutation.mutate({ id: row.id, action: 'end' })}
              >
                <Button danger icon={<StopOutlined />} loading={statusMutation.isPending}>
                  Kết thúc
                </Button>
              </Popconfirm>
            ) : null}
          </PermissionGuard>
          <PermissionGuard permissions={['campaigns.update']}>
            <Button icon={<KeyOutlined />} onClick={() => rotateMutation.mutate(row.id)} loading={rotateMutation.isPending}>
              Postback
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
            Tạo chiến dịch, cập nhật landing URL, trạng thái, hoa hồng và thông tin postback cho nhà quảng cáo.
          </p>
        </div>
        <Space wrap>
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
            label="Landing URL"
            name="landingUrl"
            rules={[
              { required: true, message: 'Nhập landing URL' },
              { type: 'url', message: 'Landing URL không hợp lệ' },
            ]}
          >
            <Input placeholder="https://shop.example.com/summer" />
          </Form.Item>

          <Form.Item label="Thời gian chạy" name="dateRange" rules={[{ required: true, message: 'Chọn thời gian' }]}>
            <DatePicker.RangePicker allowEmpty={[false, true]} style={{ width: '100%' }} />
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
        title="Thông tin postback"
        open={isCredentialModalOpen}
        okText="Đã lưu"
        cancelButtonProps={{ style: { display: 'none' } }}
        onOk={() => setIsCredentialModalOpen(false)}
        onCancel={() => setIsCredentialModalOpen(false)}
      >
        {credential ? (
          <Space direction="vertical" style={{ width: '100%' }}>
            <Typography.Text type="secondary">
              Thông tin này chỉ hiển thị sau khi tạo lại, nên lưu lại để server của nhà quảng cáo cấu hình postback.
            </Typography.Text>
            <Input
              addonBefore="Campaign code"
              value={credential.campaignCode}
              readOnly
              suffix={<CopyOutlined onClick={() => copyText(credential.campaignCode, 'campaign code')} />}
            />
            <Input
              addonBefore="API key"
              value={credential.apiKey}
              readOnly
              suffix={<CopyOutlined onClick={() => copyText(credential.apiKey, 'API key')} />}
            />
            <Input.Password
              addonBefore="Secret"
              value={credential.secret}
              readOnly
              visibilityToggle
              suffix={<CopyOutlined onClick={() => copyText(credential.secret, 'secret')} />}
            />
            <Typography.Text type="secondary">Tạo lại lúc: {new Date(credential.rotatedAt).toLocaleString('vi-VN')}</Typography.Text>
          </Space>
        ) : null}
      </Modal>
    </>
  )
}
