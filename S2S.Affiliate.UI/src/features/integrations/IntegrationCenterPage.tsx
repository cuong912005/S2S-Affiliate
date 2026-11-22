import { useQuery, useQueryClient } from '@tanstack/react-query'
import { Alert, App, Button, Card, Input, Select, Space, Table, Tag, Typography } from 'antd'
import { useEffect, useState } from 'react'
import { campaignsApi } from '../../api/campaignsApi'
import { integrationsApi, type IntegrationCreated, type PostbackAttempt, type SandboxPayload, type SandboxResult } from '../../api/integrationsApi'
import { useAuth } from '../../auth/useAuth'
import { QueryError } from '../../shared/components/QueryError'
import { legacySandboxPayload, newSandboxPayload, signSandboxPayload } from './legacySandboxProtocol'

// Khóa sandbox chỉ giữ trong phiên thao tác để việc thử tích hợp không lưu secret vào dữ liệu giao diện lâu dài.
export function IntegrationCenterPage() {
  const { currentUser, hasAnyPermission } = useAuth()
  const { message } = App.useApp()
  const cache = useQueryClient()
  const canRun = hasAnyPermission(['integration-tests.run'])
  const canReadLogs = hasAnyPermission(['postback-logs.read'])
  const [campaignId, setCampaignId] = useState<string>()
  const [sessionId, setSessionId] = useState<string>()
  const [created, setCreated] = useState<IntegrationCreated>()
  const [apiKey, setApiKey] = useState('')
  const [secret, setSecret] = useState('')
  const [clickCode, setClickCode] = useState('')
  const [payloadText, setPayloadText] = useState('')
  const [result, setResult] = useState<SandboxResult>()
  const [busy, setBusy] = useState(false)
  const [page, setPage] = useState(1)
  const [logSession, setLogSession] = useState<string>()
  const [logCode, setLogCode] = useState('')
  const [now, setNow] = useState(() => Date.now())
  useEffect(() => {
    const timer = setInterval(() => setNow(Date.now()), 1000)
    return () => clearInterval(timer)
  }, [])
  const campaigns = useQuery({ queryKey: ['integration-campaigns', currentUser?.userId], queryFn: () => campaignsApi.search({ pageIndex: 1, pageSize: 100 }) })
  const sessions = useQuery({ queryKey: ['integration-sessions', currentUser?.userId, campaignId], queryFn: () => integrationsApi.sessions(campaignId!), enabled: !!campaignId && canRun })
  const attempts = useQuery({ queryKey: ['integration-attempts', currentUser?.userId, campaignId, page, logSession, logCode],
    queryFn: () => integrationsApi.attempts(campaignId!, page, logSession, logCode), enabled: !!campaignId && canReadLogs })
  const selected = sessions.data?.find(session => session.id === sessionId) ?? (created && created.session.id === sessionId ? created.session : undefined)
  const inactive = !selected || selected.revoked || Date.parse(selected.expiresAt) <= now

  async function action(work: () => Promise<void>) {
    setBusy(true)
    try { await work() } catch (error) { message.error(error instanceof Error ? error.message : 'Thao tác thất bại. Vui lòng thử lại.') }
    finally { setBusy(false) }
  }
  function resetSession(id?: string) {
    setSessionId(id); setCreated(undefined); setApiKey(''); setSecret(''); setClickCode(''); setPayloadText(''); setResult(undefined)
  }
  async function preset(kind: 'valid' | 'bad-hmac' | 'old-timestamp' | 'duplicate') {
    await action(async () => {
      if (!clickCode) throw new Error('Tạo click sandbox trước khi chọn mẫu.')
      const request: SandboxPayload = kind === 'duplicate' && payloadText ? JSON.parse(payloadText) : newSandboxPayload(clickCode)
      request.timestamp = Math.floor(Date.now() / 1000) - (kind === 'old-timestamp' ? 600 : 0)
      const signed = await signSandboxPayload(request, secret)
      if (kind === 'bad-hmac') signed.signature = '0'.repeat(64)
      setPayloadText(JSON.stringify(signed, null, 2)); setResult(undefined)
    })
  }

  return <>
    <div className="dashboard-toolbar"><div><h1 className="page-title">Trung tâm tích hợp</h1>
      <p className="page-subtitle">Kiểm tra click, chữ ký và retry trước khi kết nối postback thật.</p></div></div>
    <Alert type="info" showIcon title="Sandbox riêng cho từng phiên" description="Dữ liệu thử không tạo conversion, hóa đơn hoặc sự kiện production. Protocol hiện hành: HMAC-SHA256 legacy, timestamp lệch tối đa 5 phút; chưa áp dụng signature v2 hay chính sách window/grace mới." />
    <Card title="1. Chọn chiến dịch" className="report-section">
      {campaigns.isError && <QueryError onRetry={() => campaigns.refetch()} />}
      <Select aria-label="Chiến dịch tích hợp" placeholder="Chọn chiến dịch" showSearch optionFilterProp="label" style={{ minWidth: 300 }} loading={campaigns.isLoading} disabled={busy}
        value={campaignId} options={campaigns.data?.items.map(campaign => ({ value: campaign.id, label: `${campaign.name} · ${campaign.campaignCode}` }))}
        onChange={id => { setCampaignId(id); resetSession(); setPage(1); setLogSession(undefined) }} />
    </Card>
    {canRun && <Card title="2. Phiên và credential sandbox" className="report-section">
      {sessions.isError && <QueryError onRetry={() => sessions.refetch()} />}
      <Space wrap>
        <Button type="primary" loading={busy} disabled={!campaignId} onClick={() => action(async () => {
          const data = await integrationsApi.create(campaignId!, crypto.randomUUID())
          resetSession(data.session.id); setCreated(data); setApiKey(data.apiKey ?? ''); setSecret(data.secret ?? '')
          await cache.invalidateQueries({ queryKey: ['integration-sessions'] })
        })}>Tạo phiên 60 phút</Button>
        <Select aria-label="Phiên sandbox" placeholder="Chọn phiên đã tạo" value={sessionId} style={{ minWidth: 300 }} onChange={resetSession} disabled={busy}
          options={sessions.data?.map(session => ({ value: session.id, label: `${session.id.slice(0, 8)} · ${session.revoked ? 'Đã thu hồi' : new Date(session.expiresAt).toLocaleString()}` }))} />
        <Button danger disabled={!sessionId || selected?.revoked} loading={busy} onClick={() => action(async () => {
          await integrationsApi.revoke(sessionId!); setApiKey(''); setSecret(''); setCreated(undefined)
          await cache.invalidateQueries({ queryKey: ['integration-sessions'] }); message.success('Đã thu hồi credential sandbox.')
        })}>Thu hồi phiên</Button>
      </Space>
      {selected && <Typography.Paragraph type="secondary">Hết hạn: {new Date(selected.expiresAt).toLocaleString()} · Hoa hồng snapshot: {selected.commissionValue} {selected.commissionType === 'Percent' ? '%' : '(cố định)'}.</Typography.Paragraph>}
      {created && <Alert type="warning" showIcon title="Credential chỉ hiển thị khi tạo" description="Sao chép vào công cụ thử của bạn. Trang chỉ giữ trong bộ nhớ; tải lại trang sẽ xóa. Credential hết hạn hoặc bị thu hồi không dùng lại được." />}
      <Space orientation="vertical" style={{ width: '100%', marginTop: 12 }}>
        <Input.Password aria-label="API key sandbox" autoComplete="off" placeholder="API key sandbox" value={apiKey} onChange={e => setApiKey(e.target.value)} />
        <Input.Password aria-label="Secret sandbox" autoComplete="off" placeholder="Secret sandbox" value={secret} onChange={e => setSecret(e.target.value)} />
      </Space>
    </Card>}
    {canRun && <Card title="3. Click và postback thử" className="report-section">
      <Space wrap><Button disabled={inactive} loading={busy} onClick={() => action(async () => {
        const click = await integrationsApi.click(sessionId!, crypto.randomUUID()); setClickCode(click.clickCode)
        setPayloadText(JSON.stringify(newSandboxPayload(click.clickCode), null, 2)); setResult(undefined)
      })}>Tạo click sandbox</Button><Typography.Text copyable={!!clickCode}>{clickCode || 'Chưa có click'}</Typography.Text></Space>
      <Typography.Paragraph type="secondary" style={{ marginTop: 12 }}>Checklist: tạo phiên → tạo click → chọn mẫu/ký payload → gửi → kiểm tra từng bước và lịch sử.</Typography.Paragraph>
      <Space wrap style={{ marginBottom: 12 }}>
        <Button disabled={inactive || !clickCode} onClick={() => preset('valid')}>Mẫu hợp lệ</Button>
        <Button disabled={inactive || !clickCode} onClick={() => preset('bad-hmac')}>Mẫu sai HMAC</Button>
        <Button disabled={inactive || !clickCode} onClick={() => preset('old-timestamp')}>Mẫu timestamp cũ</Button>
        <Button disabled={inactive || !payloadText} onClick={() => preset('duplicate')}>Ký lại cùng đơn để thử trùng</Button>
      </Space>
      <Input.TextArea aria-label="Payload sandbox" autoComplete="off" rows={14} value={payloadText} onChange={e => { setPayloadText(e.target.value); setResult(undefined) }} placeholder="Payload JSON sandbox" />
      <Space wrap style={{ marginTop: 12 }}>
        <Button loading={busy} disabled={inactive || !payloadText || !secret} onClick={() => action(async () => {
          setPayloadText(JSON.stringify(await signSandboxPayload(JSON.parse(payloadText), secret), null, 2))
        })}>Ký payload hiện tại</Button>
        <Button type="primary" loading={busy} disabled={inactive || !payloadText || !apiKey} onClick={() => action(async () => {
          const data = await integrationsApi.postback(sessionId!, apiKey, JSON.parse(payloadText)); setResult(data)
          await cache.invalidateQueries({ queryKey: ['integration-attempts'] })
        })}>Gửi postback sandbox</Button>
      </Space>
      <Typography.Paragraph type="secondary" style={{ marginTop: 12 }}>Để thử xung đột: gửi mẫu hợp lệ, sửa số tiền nhưng giữ orderId, ký và gửi lại. ConvertedAt chưa nằm trong chữ ký legacy; mẫu timestamp cũ kiểm tra giới hạn 5 phút, không phải attribution window.</Typography.Paragraph>
      {result && <><Alert type={result.accepted ? 'success' : 'error'} showIcon title={result.code} description={result.accepted ? `Hoa hồng: ${result.commissionAmount} ${result.currency}. Attempt: ${result.attemptId}` : `Đã ghi nhận kết quả kiểm tra. Attempt: ${result.attemptId}`} />
        <Table rowKey="name" size="small" pagination={false} dataSource={result.steps} columns={[
          { title: 'Bước', dataIndex: 'name' }, { title: 'Kết quả', dataIndex: 'passed', render: passed => <Tag color={passed ? 'green' : 'red'}>{passed ? 'Đạt' : 'Không đạt'}</Tag> }, { title: 'Mã', dataIndex: 'code' },
        ]} /></>}
      {!!payloadText && <details><summary>Canonical payload dùng để ký</summary><Typography.Paragraph code style={{ overflowWrap: 'anywhere' }}>{(() => { try { return legacySandboxPayload(JSON.parse(payloadText)) } catch { return 'JSON chưa hợp lệ.' } })()}</Typography.Paragraph></details>}
    </Card>}
    {canReadLogs && <Card title="Lịch sử postback · 30 ngày" className="report-section">
      <Space wrap style={{ marginBottom: 12 }}><Select aria-label="Lọc phiên" allowClear placeholder="Tất cả môi trường" style={{ minWidth: 220 }} value={logSession}
        options={sessions.data?.map(session => ({ value: session.id, label: `Sandbox ${session.id.slice(0, 8)}` }))} onChange={id => { setLogSession(id); setPage(1) }} />
        <Input.Search aria-label="Lọc mã kết quả" placeholder="Mã kết quả (accepted…)" allowClear onSearch={value => { setLogCode(value); setPage(1) }} />
        <Button disabled={!campaignId} onClick={() => attempts.refetch()}>Làm mới lịch sử</Button></Space>
      <Typography.Paragraph type="secondary">Reference đơn được băm. Nhật ký không chứa API key, signature, secret hoặc payload gốc.</Typography.Paragraph>
      {attempts.isError && <QueryError onRetry={() => attempts.refetch()} />}
      <Table<PostbackAttempt> rowKey="id" loading={attempts.isLoading} dataSource={attempts.data?.items ?? []} scroll={{ x: 1000 }}
        pagination={{ current: page, pageSize: 20, total: attempts.data?.totalItems ?? 0, showSizeChanger: false, onChange: setPage }} columns={[
          { title: 'Thời gian', dataIndex: 'occurredAt', render: value => new Date(value).toLocaleString() },
          { title: 'Môi trường', dataIndex: 'environment', render: value => <Tag color={value === 'Sandbox' ? 'blue' : 'default'}>{value}</Tag> },
          { title: 'Kết quả', dataIndex: 'code', render: (value, row) => <Tag color={row.accepted ? 'green' : 'red'}>{value}</Tag> },
          { title: 'Thời gian xử lý', dataIndex: 'durationMs', render: value => `${value} ms` },
          { title: 'Correlation', dataIndex: 'correlationId' },
          { title: 'Reference đơn (hash)', dataIndex: 'orderReference', render: value => value ? `${value.slice(0, 16)}…` : '—' },
        ]} />
    </Card>}
  </>
}
