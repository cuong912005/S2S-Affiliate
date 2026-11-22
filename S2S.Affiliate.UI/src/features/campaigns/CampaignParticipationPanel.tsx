import { useRef, useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { Alert, App, Button, Checkbox, Descriptions, Form, Input, Modal, Select, Space, Table, Tabs, Tag, Typography } from 'antd'
import type { ColumnsType } from 'antd/es/table'
import { campaignParticipationApi as api, type CampaignApplication, type CampaignMembership, type ParticipationMode } from '../../api/campaignParticipationApi'
import type { CampaignView } from '../../api/campaignsApi'
import { useAuth } from '../../auth/useAuth'
import { QueryError } from '../../shared/components/QueryError'
import { errorMessage } from '../../shared/utils/errors'

const applicationLabels = { Pending: 'Chờ duyệt', Approved: 'Đã duyệt', Rejected: 'Từ chối', Withdrawn: 'Đã rút' }
const membershipLabels = { Active: 'Đang tham gia', Suspended: 'Tạm ngưng', Left: 'Đã rời' }
type Action = { path: string; rowVersion: string; title: string; requireReason?: boolean }
type Props = { campaign: CampaignView | null; onClose: () => void }

export function CampaignParticipationPanel({ campaign, onClose }: Props) {
  const { currentUser, hasAnyPermission } = useAuth()
  const publisher = currentUser?.role === 'Publisher'
  const { message } = App.useApp()
  const client = useQueryClient()
  // Giữ khóa theo nội dung lệnh để retry dùng lại cùng danh tính thay vì tạo đăng ký mới.
  const keys = useRef(new Map<string, string>())
  const [acceptedTerms, setAcceptedTerms] = useState<number | null>(null)
  const [applicationTermsVersion, setApplicationTermsVersion] = useState<number | null>(null)
  const [applyOpen, setApplyOpen] = useState(false)
  const [action, setAction] = useState<Action | null>(null)
  const [reason, setReason] = useState('')
  const [termsDocument, setTermsDocument] = useState<{ campaignId: string; version: number } | null>(null)
  const [configuration, setConfiguration] = useState<{ participationMode: ParticipationMode; termsContent: string; rowVersion: string } | null>(null)
  const [page, setPage] = useState(1)
  const [memberPage, setMemberPage] = useState(1)
  const [applicationStatus, setApplicationStatus] = useState<string | undefined>()
  const [form] = Form.useForm<{ channelUrl: string; trafficType: string }>()
  const detail = useQuery({ queryKey: ['campaign-participation', campaign?.id], queryFn: () => api.get(campaign!.id), enabled: !!campaign })
  const applications = useQuery({ queryKey: ['campaign-applications', campaign?.id, page, applicationStatus], queryFn: () => api.applications({ campaignId: campaign?.id, pageIndex: page, pageSize: 10, status: applicationStatus }) })
  const memberships = useQuery({ queryKey: ['campaign-memberships', campaign?.id, memberPage], queryFn: () => api.memberships({ campaignId: campaign?.id, pageIndex: memberPage, pageSize: 10 }), enabled: !publisher && !!campaign })
  const historicalTerms = useQuery({ queryKey: ['campaign-terms', termsDocument?.campaignId, termsDocument?.version], queryFn: () => api.terms(termsDocument!.campaignId, termsDocument!.version), enabled: !!termsDocument })
  const stableKey = (path: string, body: object) => {
    const fingerprint = JSON.stringify([path, body])
    if (!keys.current.has(fingerprint)) keys.current.set(fingerprint, crypto.randomUUID())
    return keys.current.get(fingerprint)!
  }
  const refresh = async () => {
    await Promise.all(['campaign-participation', 'campaign-applications', 'campaign-memberships', 'campaigns'].map(key => client.invalidateQueries({ queryKey: [key] })))
  }
  const command = useMutation({
    mutationFn: ({ path, body }: { path: string; body: object }) => api.command(path, { ...body, idempotencyKey: stableKey(path, body) }),
    onSuccess: async () => { message.success('Đã cập nhật trạng thái tham gia.'); setApplyOpen(false); setAction(null); setReason(''); setAcceptedTerms(null); form.resetFields(); await refresh() },
    onError: error => message.error(errorMessage(error, 'Không thể cập nhật trạng thái tham gia.')),
  })
  const configure = useMutation({
    mutationFn: (body: NonNullable<typeof configuration>) => api.configure(campaign!.id, { ...body, idempotencyKey: stableKey(`configure:${campaign!.id}`, body) }),
    onSuccess: async () => { message.success('Đã lưu điều khoản và chế độ tham gia.'); setConfiguration(null); await refresh() },
    onError: error => message.error(errorMessage(error, 'Không thể lưu điều khoản.')),
  })
  const openAction = (path: string, rowVersion: string, title: string, requireReason = false) => { setAction({ path, rowVersion, title, requireReason }); setReason('') }
  const applicationColumns: ColumnsType<CampaignApplication> = [
    ...(!campaign ? [{ title: 'Chiến dịch', dataIndex: 'campaignId', ellipsis: true }] : []),
    ...(!publisher ? [{ title: 'Publisher', dataIndex: 'publisherId', ellipsis: true }] : []),
    { title: 'Kênh quảng bá', dataIndex: 'channelUrl', render: (v: string) => <Typography.Link href={v} target="_blank" rel="noreferrer">{v}</Typography.Link> },
    { title: 'Nguồn', dataIndex: 'trafficType' },
    { title: 'Điều khoản', dataIndex: 'termsVersion', render: (v: number, row) => <Button type="link" onClick={() => setTermsDocument({ campaignId: row.campaignId, version: v })}>Phiên bản {v}</Button> },
    { title: 'Trạng thái', dataIndex: 'status', render: (v: CampaignApplication['status']) => <Tag>{applicationLabels[v]}</Tag> },
    { title: 'Gửi lúc', dataIndex: 'submittedAt', render: (v: string) => new Date(v).toLocaleString('vi-VN') },
    { title: 'Lý do', dataIndex: 'reason' },
    { title: 'Thao tác', render: (_, row) => row.status === 'Pending' ? <Space>
      {publisher ? <Button onClick={() => openAction(`campaign-applications/${row.id}/withdraw`, row.rowVersion, 'Rút đơn đăng ký')}>Rút đơn</Button> : hasAnyPermission(['campaign-applications.review']) && <>
        <Button onClick={() => openAction(`campaign-applications/${row.id}/approve`, row.rowVersion, 'Duyệt đơn đăng ký')}>Duyệt</Button>
        <Button danger onClick={() => openAction(`campaign-applications/${row.id}/reject`, row.rowVersion, 'Từ chối đơn đăng ký', true)}>Từ chối</Button>
      </>}
    </Space> : null },
  ]
  const memberColumns: ColumnsType<CampaignMembership> = [
    { title: 'Publisher', dataIndex: 'publisherId', ellipsis: true },
    { title: 'Trạng thái', dataIndex: 'status', render: (v: CampaignMembership['status']) => <Tag>{membershipLabels[v]}</Tag> },
    { title: 'Nguồn tham gia', dataIndex: 'origin' },
    { title: 'Điều khoản', dataIndex: 'termsVersion', render: (v: number, row) => <Button type="link" onClick={() => setTermsDocument({ campaignId: row.campaignId, version: v })}>Phiên bản {v}</Button> },
    { title: 'Lý do', dataIndex: 'reason' },
    { title: 'Thao tác', render: (_, row) => hasAnyPermission(['campaign-memberships.suspend']) && <>
      {row.status === 'Active' && <Button danger onClick={() => openAction(`campaign-memberships/${row.id}/suspend`, row.rowVersion, 'Tạm ngưng đối tác', true)}>Tạm ngưng</Button>}
      {row.status === 'Suspended' && <Button onClick={() => openAction(`campaign-memberships/${row.id}/resume`, row.rowVersion, 'Khôi phục đối tác')}>Khôi phục</Button>}
    </> },
  ]
  const d = detail.data
  return <>
    <Modal title={campaign ? `Tham gia — ${campaign.name}` : publisher ? 'Đơn đăng ký của tôi' : 'Đơn đăng ký tham gia'} open onCancel={onClose} footer={null} width={1150} destroyOnHidden>
      {detail.isError && <QueryError onRetry={() => detail.refetch()} />}
      {campaign && d && <Space direction="vertical" style={{ width: '100%', marginBottom: 20 }}>
        <Descriptions size="small" column={2} items={[
          { key: 'mode', label: 'Chế độ', children: d.participationMode === 'Open' ? 'Tham gia trực tiếp' : 'Yêu cầu duyệt' },
          { key: 'version', label: 'Điều khoản', children: `Phiên bản ${d.termsVersion}` },
          ...(publisher ? [{ key: 'status', label: 'Trạng thái của bạn', children: d.membership ? membershipLabels[d.membership.status] : d.application ? applicationLabels[d.application.status] : 'Chưa tham gia' }] : []),
        ]} />
        <Typography.Paragraph style={{ whiteSpace: 'pre-wrap', maxHeight: 240, overflow: 'auto' }}>{d.termsContent}</Typography.Paragraph>
        {publisher && <>
          {d.membership?.status === 'Suspended' && <Alert type="warning" showIcon message="Quan hệ tham gia đang tạm ngưng. Hãy liên hệ nhà quảng cáo để được khôi phục." />}
          {(!d.membership || d.membership.status === 'Left') && d.application?.status !== 'Pending' && <>
            <Checkbox checked={acceptedTerms === d.termsVersion} onChange={e => setAcceptedTerms(e.target.checked ? d.termsVersion : null)}>Tôi đồng ý với điều khoản phiên bản {d.termsVersion}</Checkbox>
            <Button type="primary" disabled={acceptedTerms !== d.termsVersion} loading={command.isPending} onClick={() => {
              if (d.participationMode === 'Open') command.mutate({ path: `campaigns/${campaign.id}/join`, body: { termsVersion: d.termsVersion } })
              else { setApplicationTermsVersion(d.termsVersion); setApplyOpen(true) }
            }}>{d.participationMode === 'Open' ? 'Tham gia chiến dịch' : 'Gửi đơn đăng ký'}</Button>
          </>}
          {d.membership?.status === 'Active' && <Button onClick={() => openAction(`campaign-memberships/${d.membership!.id}/leave`, d.membership!.rowVersion, 'Rời chiến dịch')}>Rời chiến dịch</Button>}
        </>}
        {!publisher && hasAnyPermission(['campaign-participation.configure']) && <Button onClick={() => setConfiguration({ participationMode: d.participationMode, termsContent: d.termsContent, rowVersion: d.rowVersion })}>Cấu hình điều khoản & tham gia</Button>}
      </Space>}
      <Tabs items={[
        { key: 'applications', label: publisher ? 'Đơn đăng ký của tôi' : 'Đơn đăng ký', children: <>
          <Space style={{ marginBottom: 12 }}><Select allowClear placeholder="Tất cả trạng thái" style={{ width: 190 }} value={applicationStatus} onChange={v => { setApplicationStatus(v); setPage(1) }} options={Object.entries(applicationLabels).map(([value, label]) => ({ value, label }))} /><Button onClick={() => applications.refetch()}>Tải lại</Button></Space>
          {applications.isError && <QueryError onRetry={() => applications.refetch()} />}
          <Table rowKey="id" columns={applicationColumns} dataSource={applications.data?.items ?? []} loading={applications.isFetching} scroll={{ x: 1050 }} pagination={{ current: page, pageSize: 10, total: applications.data?.totalItems, onChange: setPage }} />
        </> },
        ...(!publisher && campaign ? [{ key: 'memberships', label: 'Đối tác tham gia', children: <>
          {memberships.isError && <QueryError onRetry={() => memberships.refetch()} />}
          <Table rowKey="id" columns={memberColumns} dataSource={memberships.data?.items ?? []} loading={memberships.isFetching} scroll={{ x: 900 }} pagination={{ current: memberPage, pageSize: 10, total: memberships.data?.totalItems, onChange: setMemberPage }} />
        </> }] : []),
      ]} />
    </Modal>
    <Modal title={`Điều khoản phiên bản ${termsDocument?.version ?? ''}`} open={!!termsDocument} onCancel={() => setTermsDocument(null)} footer={null} loading={historicalTerms.isLoading}>
      {historicalTerms.isError && <QueryError onRetry={() => historicalTerms.refetch()} />}
      <Typography.Paragraph style={{ whiteSpace: 'pre-wrap' }}>{historicalTerms.data?.content}</Typography.Paragraph>
    </Modal>
    <Modal title="Gửi đơn tham gia chiến dịch" open={applyOpen} onCancel={() => setApplyOpen(false)} onOk={() => form.submit()} confirmLoading={command.isPending} okText="Gửi đơn" cancelText="Hủy">
      <Typography.Paragraph>Áp dụng điều khoản phiên bản {applicationTermsVersion} đã đọc và đồng ý.</Typography.Paragraph>
      <Form form={form} layout="vertical" onFinish={values => command.mutate({ path: `campaigns/${campaign!.id}/applications`, body: { ...values, termsVersion: applicationTermsVersion } })}>
        <Form.Item name="channelUrl" label="Địa chỉ kênh quảng bá" rules={[{ required: true, type: 'url', message: 'Nhập địa chỉ HTTP/HTTPS hợp lệ' }]}><Input maxLength={1000} placeholder="https://..." /></Form.Item>
        <Form.Item name="trafficType" label="Loại nguồn truy cập" rules={[{ required: true, whitespace: true, message: 'Nhập loại nguồn truy cập' }]}><Input maxLength={100} placeholder="Website, mạng xã hội, nội dung..." /></Form.Item>
      </Form>
    </Modal>
    <Modal title={action?.title} open={!!action} onCancel={() => setAction(null)} okText="Xác nhận" cancelText="Hủy" confirmLoading={command.isPending} onOk={() => {
      if (action?.requireReason && !reason.trim()) { message.error('Vui lòng nhập lý do.'); return }
      if (action) command.mutate({ path: action.path, body: { rowVersion: action.rowVersion, reason: reason.trim() || null } })
    }}>
      <Typography.Paragraph>{action?.title === 'Rời chiến dịch' ? 'Bạn sẽ không nhận lượt truy cập mới từ các liên kết của chiến dịch này.' : 'Xác nhận thay đổi trạng thái tham gia chiến dịch.'}</Typography.Paragraph>
      <Input.TextArea aria-label="Lý do" maxLength={2000} value={reason} onChange={e => setReason(e.target.value)} placeholder={action?.requireReason ? 'Lý do (bắt buộc)' : 'Ghi chú (tùy chọn)'} />
    </Modal>
    <Modal title="Cấu hình tham gia chiến dịch" open={!!configuration} onCancel={() => setConfiguration(null)} onOk={() => configuration && configure.mutate(configuration)} confirmLoading={configure.isPending} okText="Lưu điều khoản" cancelText="Hủy">
      <Space direction="vertical" style={{ width: '100%' }}>
        <Typography.Text>Chế độ tham gia</Typography.Text>
        <Select aria-label="Chế độ tham gia" style={{ width: '100%' }} value={configuration?.participationMode} onChange={participationMode => setConfiguration(v => v && ({ ...v, participationMode }))} options={[{ value: 'Open', label: 'Tham gia trực tiếp' }, { value: 'ApprovalRequired', label: 'Yêu cầu duyệt' }]} />
        <Typography.Text>Điều khoản</Typography.Text>
        <Input.TextArea aria-label="Nội dung điều khoản" rows={8} maxLength={20000} value={configuration?.termsContent} onChange={e => setConfiguration(v => v && ({ ...v, termsContent: e.target.value }))} />
        <Typography.Text type="secondary">Thay đổi nội dung tạo phiên bản mới. Điều khoản của các đơn đã gửi được giữ nguyên.</Typography.Text>
      </Space>
    </Modal>
  </>
}
