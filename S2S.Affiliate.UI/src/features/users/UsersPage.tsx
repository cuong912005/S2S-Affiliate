import { QueryError } from '../../shared/components/QueryError'
import { errorMessage } from '../../shared/utils/errors'
import {
  EditOutlined,
  LockOutlined,
  PlusOutlined,
  ReloadOutlined,
  SearchOutlined,
  UnlockOutlined,
  UserSwitchOutlined,
} from '@ant-design/icons'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import {
  App,
  Button,
  Card,
  Form,
  Input,
  Modal,
  Popconfirm,
  Select,
  Space,
  Table,
  Tag,
  Typography,
} from 'antd'
import type { ColumnsType, TablePaginationConfig } from 'antd/es/table'
import { useMemo, useState } from 'react'

import { usersApi, type CreateUserRequest, type UpdateUserRequest, type UserStatus, type UserView } from '../../api/usersApi'
import type { SystemRole } from '../../auth/authTypes'
import { PermissionGuard } from '../../auth/PermissionGuard'
import { useAuth } from '../../auth/useAuth'
import { displayLabel, roleLabels, userStatusLabels } from '../../shared/constants/displayLabels'
import type { QueryFilter } from '../../shared/types/api'

type UserFormValue = {
  email: string
  password?: string
  displayName?: string
  role: SystemRole
  status: UserStatus
}

const roleOptions: Array<{ label: string; value: SystemRole }> = [
  { label: 'Quản trị viên', value: 'Admin' },
  { label: 'Nhà quảng cáo', value: 'Advertiser' },
  { label: 'Nhà phân phối', value: 'Publisher' },
]

const statusOptions: Array<{ label: string; value: UserStatus }> = [
  { label: 'Đang hoạt động', value: 'Active' },
  { label: 'Đã khóa', value: 'Locked' },
  { label: 'Đã xóa', value: 'Deleted' },
]

const roleColor: Record<SystemRole, string> = {
  Admin: 'blue',
  Advertiser: 'purple',
  Publisher: 'green',
}

const statusColor: Record<UserStatus, string> = {
  Active: 'green',
  Locked: 'red',
  Deleted: 'default',
}

// Đổi vai trò và khóa tài khoản có quyền riêng vì các thao tác này ảnh hưởng phiên truy cập hiện tại.
export function UsersPage() {
  const [form] = Form.useForm<UserFormValue>()
  const { message } = App.useApp()
  const queryClient = useQueryClient()
  const { hasPermission } = useAuth()
  const [search, setSearch] = useState('')
  const [pageIndex, setPageIndex] = useState(1)
  const [pageSize, setPageSize] = useState(10)
  const [editingUser, setEditingUser] = useState<UserView | null>(null)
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

  const usersQuery = useQuery({
    queryKey: ['users', filter],
    queryFn: () => usersApi.search(filter),
  })

  const invalidateUsers = () => queryClient.invalidateQueries({ queryKey: ['users'] })

  const createMutation = useMutation({
    mutationFn: (request: CreateUserRequest) => usersApi.create(request),
    onSuccess: async () => {
      message.success('Tạo người dùng thành công.')
      setIsModalOpen(false)
      form.resetFields()
      await invalidateUsers()
    },
    onError: (error) => message.error(errorMessage(error, 'Tạo người dùng thất bại.')),
  })

  const updateMutation = useMutation({
    mutationFn: ({ id, request }: { id: string; request: UpdateUserRequest }) => usersApi.update(id, request),
    onSuccess: async () => {
      message.success('Cập nhật người dùng thành công.')
      setIsModalOpen(false)
      setEditingUser(null)
      form.resetFields()
      await invalidateUsers()
    },
    onError: (error) => message.error(errorMessage(error, 'Cập nhật người dùng thất bại.')),
  })

  const roleMutation = useMutation({
    mutationFn: ({ id, role, rowVersion }: { id: string; role: SystemRole; rowVersion: string }) => usersApi.changeRole(id, { role, rowVersion }),
    onSuccess: async () => {
      message.success('Đổi vai trò thành công.')
      await invalidateUsers()
    },
    onError: (error) => message.error(errorMessage(error, 'Đổi vai trò thất bại.')),
  })

  const lockMutation = useMutation({
    mutationFn: ({ id, locked, rowVersion }: { id: string; locked: boolean; rowVersion: string }) => (locked ? usersApi.unlock(id, rowVersion) : usersApi.lock(id, rowVersion)),
    onSuccess: async (_data, variables) => {
      message.success(variables.locked ? 'Mở khóa tài khoản thành công.' : 'Khóa tài khoản thành công.')
      await invalidateUsers()
    },
    onError: (error) => message.error(errorMessage(error, 'Thao tác tài khoản thất bại.')),
  })

  const openCreateModal = () => {
    setEditingUser(null)
    form.setFieldsValue({
      role: 'Publisher',
      status: 'Active',
    })
    setIsModalOpen(true)
  }

  const openEditModal = (user: UserView) => {
    setEditingUser(user)
    form.setFieldsValue({
      email: user.email,
      displayName: user.displayName ?? undefined,
      role: user.role,
      status: user.status,
    })
    setIsModalOpen(true)
  }

  const closeModal = () => {
    setIsModalOpen(false)
    setEditingUser(null)
    form.resetFields()
  }

  const submitForm = async (values: UserFormValue) => {
    if (editingUser) {
      updateMutation.mutate({
        id: editingUser.id,
        request: {
          displayName: values.displayName || null,
          status: values.status,
          rowVersion: editingUser.rowVersion,
        },
      })
      return
    }

    createMutation.mutate({
      email: values.email,
      password: values.password ?? '',
      role: values.role,
      displayName: values.displayName || null,
    })
  }

  const columns: ColumnsType<UserView> = [
    {
      title: 'Email',
      dataIndex: 'email',
      render: (value: string, row) => (
        <Space direction="vertical" size={0}>
          <Typography.Text strong>{value}</Typography.Text>
          <Typography.Text type="secondary">{row.displayName || 'Chưa có tên hiển thị'}</Typography.Text>
        </Space>
      ),
    },
    {
      title: 'Vai trò',
      dataIndex: 'role',
      width: 180,
      render: (value: SystemRole, row) =>
        hasPermission('users.change-role') ? (
          <Select
            value={value}
            options={roleOptions}
            style={{ width: 150 }}
            onChange={(role) => roleMutation.mutate({ id: row.id, role, rowVersion: row.rowVersion })}
            disabled={roleMutation.isPending}
          />
        ) : (
          <Tag color={roleColor[value]}>{displayLabel(roleLabels, value)}</Tag>
        ),
    },
    {
      title: 'Trạng thái',
      dataIndex: 'status',
      width: 130,
      render: (value: UserStatus) => <Tag color={statusColor[value]}>{displayLabel(userStatusLabels, value)}</Tag>,
    },
    {
      title: 'Sai đăng nhập',
      dataIndex: 'failedLoginCount',
      align: 'right',
      width: 120,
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
          <PermissionGuard permissions={['users.update']}>
            <Button icon={<EditOutlined />} onClick={() => openEditModal(row)}>
              Sửa
            </Button>
          </PermissionGuard>
          <PermissionGuard permissions={['users.lock']}>
            <Popconfirm
              title={row.status === 'Locked' ? 'Mở khóa tài khoản?' : 'Khóa tài khoản?'}
              okText="Đồng ý"
              cancelText="Hủy"
              onConfirm={() => lockMutation.mutate({ id: row.id, locked: row.status === 'Locked', rowVersion: row.rowVersion })}
            >
              <Button
                danger={row.status !== 'Locked'}
                icon={row.status === 'Locked' ? <UnlockOutlined /> : <LockOutlined />}
                loading={lockMutation.isPending}
              >
                {row.status === 'Locked' ? 'Mở khóa' : 'Khóa'}
              </Button>
            </Popconfirm>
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
          <h1 className="page-title">Quản lý người dùng</h1>
          <p className="page-subtitle">Quản trị viên tạo tài khoản, cập nhật thông tin, đổi vai trò và khóa/mở khóa tài khoản.</p>
        </div>
        <Space wrap>
          <Button icon={<ReloadOutlined />} onClick={() => usersQuery.refetch()} loading={usersQuery.isFetching}>
            Tải lại
          </Button>
          <PermissionGuard permissions={['users.create']}>
            <Button type="primary" icon={<PlusOutlined />} onClick={openCreateModal}>
              Tạo người dùng
            </Button>
          </PermissionGuard>
        </Space>
      </div>

      {usersQuery.isError && <QueryError onRetry={() => usersQuery.refetch()} />}
      <Card style={{ marginTop: 16 }}>
        <Space.Compact style={{ width: '100%', maxWidth: 520 }}>
          <Input
            allowClear
            placeholder="Tìm theo email hoặc tên hiển thị"
            prefix={<SearchOutlined />}
            value={search}
            onChange={(event) => {
              setSearch(event.target.value)
              setPageIndex(1)
            }}
          />
          <Button icon={<SearchOutlined />} onClick={() => usersQuery.refetch()}>
            Tìm
          </Button>
        </Space.Compact>
      </Card>

      <Card style={{ marginTop: 16 }}>
        <Table<UserView>
          rowKey="id"
          columns={columns}
          dataSource={usersQuery.data?.items ?? []}
          loading={usersQuery.isLoading || usersQuery.isFetching}
          onChange={handleTableChange}
          pagination={{
            current: usersQuery.data?.pageIndex ?? pageIndex,
            pageSize: usersQuery.data?.pageSize ?? pageSize,
            total: usersQuery.data?.totalItems ?? 0,
            showSizeChanger: true,
          }}
          scroll={{ x: 1000 }}
        />
      </Card>

      <Modal
        title={
          <Space>
            <UserSwitchOutlined />
            {editingUser ? 'Cập nhật người dùng' : 'Tạo người dùng'}
          </Space>
        }
        open={isModalOpen}
        okText={editingUser ? 'Lưu thay đổi' : 'Tạo người dùng'}
        cancelText="Hủy"
        onCancel={closeModal}
        onOk={() => form.submit()}
        confirmLoading={isSaving}
        destroyOnHidden
      >
        <Form<UserFormValue> form={form} layout="vertical" onFinish={submitForm}>
          <Form.Item
            label="Email"
            name="email"
            rules={[
              { required: true, message: 'Nhập email' },
              { type: 'email', message: 'Email không hợp lệ' },
            ]}
          >
            <Input disabled={Boolean(editingUser)} />
          </Form.Item>

          {!editingUser ? (
            <Form.Item label="Mật khẩu" name="password" rules={[{ required: true, message: 'Nhập mật khẩu' }]}>
              <Input.Password />
            </Form.Item>
          ) : null}

          <Form.Item label="Tên hiển thị" name="displayName">
            <Input />
          </Form.Item>

          <Form.Item label="Vai trò" name="role" rules={[{ required: true, message: 'Chọn vai trò' }]}>
            <Select options={roleOptions} disabled={Boolean(editingUser)} />
          </Form.Item>

          <Form.Item label="Trạng thái" name="status" rules={[{ required: true, message: 'Chọn trạng thái' }]}>
            <Select options={statusOptions} disabled={!editingUser} />
          </Form.Item>
        </Form>
      </Modal>
    </>
  )
}
