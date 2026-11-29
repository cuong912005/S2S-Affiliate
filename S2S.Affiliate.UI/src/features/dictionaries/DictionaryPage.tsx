import { DeleteOutlined, EditOutlined, EyeOutlined, PlusOutlined, ReloadOutlined } from '@ant-design/icons'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { App, Button, Card, Descriptions, Drawer, Form, Input, Modal, Select, Space, Switch, Table, Tag } from 'antd'
import type { ColumnsType } from 'antd/es/table'
import { useState, type ReactNode } from 'react'
import dayjs from 'dayjs'

import type { DictionaryEntry } from '../../api/dictionariesApi'
import { PermissionGuard } from '../../auth/PermissionGuard'
import { useAuth } from '../../auth/useAuth'
import { QueryError } from '../../shared/components/QueryError'
import type { PagedResult, QueryFilter, Versioned } from '../../shared/types/api'
import { errorMessage } from '../../shared/utils/errors'

const formatDateTime = (value?: string | null) => value ? dayjs(value).format('DD/MM/YYYY HH:mm') : '—'

type Values = { name: string; isActive: boolean }
type Props<TRequest extends Values, TView extends TRequest & DictionaryEntry> = {
  resource: string
  title: string
  singular: string
  searchPlaceholder: string
  api: {
    search: (filter: QueryFilter) => Promise<PagedResult<TView>>
    get: (id: string) => Promise<TView>
    create: (request: TRequest) => Promise<{ id: string }>
    update: (id: string, request: TRequest & Versioned) => Promise<void>
    remove: (id: string, rowVersion: string) => Promise<void>
  }
  defaults: TRequest
  toRequest: (values: TRequest) => TRequest
  fields: ReactNode
  columns: ColumnsType<TView>
  details: (row: TView) => Array<{ key: string; label: string; children: ReactNode }>
}

export function DictionaryPage<TRequest extends Values, TView extends TRequest & DictionaryEntry>({
  resource, title, singular, searchPlaceholder, api, defaults, toRequest, fields, columns, details,
}: Props<TRequest, TView>) {
  const [form] = Form.useForm()
  const { message } = App.useApp()
  const { currentUser } = useAuth()
  const queryClient = useQueryClient()
  const [search, setSearch] = useState('')
  const [active, setActive] = useState<boolean | undefined>()
  const [pageIndex, setPageIndex] = useState(1)
  const [pageSize, setPageSize] = useState(10)
  const [editing, setEditing] = useState<TView | null>(null)
  const [open, setOpen] = useState(false)
  const [detailId, setDetailId] = useState<string | null>(null)
  const [deleting, setDeleting] = useState<TView | null>(null)

  const filter: QueryFilter = {
    pageIndex, pageSize, search: search.trim() || undefined,
    conditions: active === undefined ? [] : [{ field: 'isActive', operator: 'Equal', value: active }],
    sorts: [{ field: 'createdAt', direction: 'Desc' }],
  }
  const list = useQuery({ queryKey: [resource, 'list', filter], queryFn: () => api.search(filter) })
  const detail = useQuery({
    queryKey: [resource, 'detail', detailId], queryFn: () => api.get(detailId!), enabled: detailId !== null,
  })
  const invalidate = () => queryClient.invalidateQueries({ queryKey: [resource] })
  const close = () => { setOpen(false); setEditing(null); form.resetFields() }
  const save = useMutation({
    mutationFn: async ({ request, snapshot }: { request: TRequest; snapshot: TView | null }) => {
      if (snapshot) await api.update(snapshot.id, { ...request, rowVersion: snapshot.rowVersion })
      else await api.create(request)
    },
    onSuccess: async () => {
      message.success(`Đã lưu ${singular}.`)
      close()
      await invalidate()
    },
    // Giữ nguyên nội dung và phiên bản của form khi lưu lỗi, kể cả khi danh sách được tải lại.
    onError: (error) => message.error(errorMessage(error, `Không thể lưu ${singular}.`)),
  })
  const remove = useMutation({
    mutationFn: (snapshot: TView) => api.remove(snapshot.id, snapshot.rowVersion),
    onSuccess: async () => {
      message.success(`Đã xóa ${singular}.`)
      setDeleting(null)
      if ((list.data?.items.length ?? 0) === 1 && pageIndex > 1) setPageIndex(pageIndex - 1)
      await invalidate()
    },
    onError: (error) => message.error(errorMessage(error, `Không thể xóa ${singular}.`)),
  })
  const openForm = (row: TView | null) => {
    setEditing(row)
    form.resetFields()
    form.setFields(Object.entries(row ?? defaults).map(([name, value]) => ({ name, value })))
    setOpen(true)
  }
  const tableColumns: ColumnsType<TView> = [
    ...columns,
    ...(currentUser?.role === 'Admin' ? [{ title: 'Chủ sở hữu', dataIndex: 'advertiserId', width: 220, ellipsis: true }] : []),
    { title: 'Trạng thái', dataIndex: 'isActive', width: 150, render: (value: boolean) => <Tag color={value ? 'green' : 'default'}>{value ? 'Đang hoạt động' : 'Ngừng hoạt động'}</Tag> },
    { title: 'Thao tác', key: 'actions', width: 280, render: (_, row) => <Space wrap>
      <Button icon={<EyeOutlined />} onClick={() => setDetailId(row.id)}>Chi tiết</Button>
      <PermissionGuard permissions={[`${resource}.update`]}><Button icon={<EditOutlined />} onClick={() => openForm(row)}>Sửa</Button></PermissionGuard>
      <PermissionGuard permissions={[`${resource}.delete`]}><Button danger icon={<DeleteOutlined />} onClick={() => setDeleting(row)}>Xóa</Button></PermissionGuard>
    </Space> },
  ]

  return <>
    <div className="dashboard-toolbar">
      <div><h1 className="page-title">{title}</h1><p className="page-subtitle">{currentUser?.role === 'Admin' ? 'Quản lý danh mục trong toàn hệ thống.' : 'Quản lý danh mục của bạn để ghi nhận chuyển đổi và lập báo cáo.'}</p></div>
      <Space wrap>
        <Button icon={<ReloadOutlined />} loading={list.isFetching} onClick={() => list.refetch()}>Tải lại</Button>
        <PermissionGuard permissions={[`${resource}.create`]}><Button type="primary" icon={<PlusOutlined />} onClick={() => openForm(null)}>Thêm {singular}</Button></PermissionGuard>
      </Space>
    </div>
    {list.isError && <QueryError description={errorMessage(list.error, 'Không thể tải danh mục.')} onRetry={() => list.refetch()} />}
    <Card style={{ marginTop: 16 }}>
      <div style={{ display: 'flex', flexWrap: 'wrap', gap: 12 }}>
        <Input.Search allowClear aria-label="Tìm kiếm danh mục" placeholder={searchPlaceholder} onSearch={(value) => { setSearch(value); setPageIndex(1) }} style={{ width: 320, maxWidth: '100%' }} />
        <Select aria-label="Lọc trạng thái" placeholder="Tất cả trạng thái" allowClear value={active === undefined ? undefined : active ? 'active' : 'inactive'} style={{ width: 200 }} onChange={(value) => { setActive(value === undefined ? undefined : value === 'active'); setPageIndex(1) }} options={[{ value: 'active', label: 'Đang hoạt động' }, { value: 'inactive', label: 'Ngừng hoạt động' }]} />
      </div>
    </Card>
    <Card style={{ marginTop: 16 }}>
      <Table<TView> rowKey="id" columns={tableColumns} dataSource={list.data?.items ?? []} loading={list.isFetching}
        locale={{ emptyText: 'Chưa có dữ liệu phù hợp.' }} scroll={{ x: 1000 }}
        pagination={{ current: pageIndex, pageSize, total: list.data?.totalItems ?? 0, showSizeChanger: true }}
        onChange={(pagination) => { setPageIndex(pagination.pageSize !== pageSize ? 1 : pagination.current ?? 1); setPageSize(pagination.pageSize ?? 10) }} />
    </Card>
    <Modal title={`${editing ? 'Cập nhật' : 'Thêm'} ${singular}`} open={open} onCancel={close} onOk={() => form.submit()} okText="Lưu thay đổi" cancelText="Hủy" confirmLoading={save.isPending} cancelButtonProps={{ disabled: save.isPending }} closable={!save.isPending} mask={{ closable: !save.isPending }} width={640}>
      <Form form={form} layout="vertical" initialValues={defaults} disabled={save.isPending} onFinish={(values) => save.mutate({ request: toRequest(values), snapshot: editing })}>
        {fields}
        <Form.Item name="isActive" label="Đang hoạt động" valuePropName="checked"><Switch /></Form.Item>
      </Form>
    </Modal>
    <Modal title={`Xóa ${singular}?`} open={deleting !== null} onCancel={() => setDeleting(null)} onOk={() => deleting && remove.mutate(deleting)} okText="Xóa" cancelText="Hủy" okButtonProps={{ danger: true }} confirmLoading={remove.isPending} cancelButtonProps={{ disabled: remove.isPending }} closable={!remove.isPending} mask={{ closable: !remove.isPending }}>
      <p>Bạn muốn xóa “{deleting?.name}” khỏi danh mục?</p>
    </Modal>
    <Drawer title={`Chi tiết ${singular}`} open={detailId !== null} onClose={() => setDetailId(null)} size={560}>
      {detail.isError ? <QueryError description={errorMessage(detail.error, 'Không thể tải chi tiết.')} onRetry={() => detail.refetch()} /> : <Card loading={detail.isFetching}>
        {detailId && detail.data && <Descriptions column={1} items={[
          ...details(detail.data),
          { key: 'status', label: 'Trạng thái', children: detail.data.isActive ? 'Đang hoạt động' : 'Ngừng hoạt động' },
          { key: 'owner', label: 'Chủ sở hữu', children: detail.data.advertiserId },
          { key: 'created', label: 'Ngày tạo', children: formatDateTime(detail.data.createdAt) },
          { key: 'updated', label: 'Cập nhật lần cuối', children: formatDateTime(detail.data.updatedAt) },
        ]} />}
      </Card>}
    </Drawer>
  </>
}
