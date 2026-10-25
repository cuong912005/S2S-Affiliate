import { errorMessage } from '../../shared/utils/errors'
import { ExperimentOutlined, ReloadOutlined, SafetyCertificateOutlined } from '@ant-design/icons'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { App, Button, Card, Col, DatePicker, Descriptions, Form, Input, InputNumber, Row, Select, Space, Statistic, Table, Tag, Typography } from 'antd'
import type { ColumnsType } from 'antd/es/table'
import dayjs, { type Dayjs } from 'dayjs'
import { useState } from 'react'

import { fraudApi, type FraudDecision, type FraudEvaluationRequest, type FraudEvaluationResponse, type FraudModelStatus, type FraudModelVersion, type FraudReviewCase, type FraudReviewStatus, type FraudReviewUpdateRequest, type FraudRuleSnapshot, type FraudRuleStatus } from '../../api/fraudApi'
import { datasetScopeLabels, displayLabel, fraudActionLabels, fraudDecisionLabels, fraudModelStatusLabels, fraudResolutionLabels, fraudReviewStatusLabels, fraudRuleStatusLabels, objectTypeLabels, scoringModeLabels, severityLabels } from '../../shared/constants/displayLabels'
import { QueryError } from '../../shared/components/QueryError'

type FraudFormValue = {
  objectType: string
  objectId: string
  campaignId?: string
  publisherId?: string
  ipAddress?: string
  userAgent?: string
  orderAmount?: number
  occurredAt: Dayjs
}

const decisionColor: Record<FraudDecision, string> = {
  Valid: 'green',
  Suspicious: 'red',
}

const ruleStatusColor: Record<FraudRuleStatus, string> = {
  Draft: 'default',
  Testing: 'blue',
  Active: 'green',
  Disabled: 'orange',
  Archived: 'default',
}

export function FraudPage() {
  const [form] = Form.useForm<FraudFormValue>()
  const { message } = App.useApp()
  const queryClient = useQueryClient()
  const [reviewStatus, setReviewStatus] = useState<FraudReviewStatus | undefined>()

  const rulesQuery = useQuery({
    queryKey: ['fraud-rules'],
    queryFn: fraudApi.getRules,
  })

  const healthQuery = useQuery({
    queryKey: ['fraud-health'],
    queryFn: fraudApi.health,
    retry: false,
  })

  const alertsQuery = useQuery({
    queryKey: ['fraud-alerts'],
    queryFn: fraudApi.getAlerts,
    refetchInterval: 15_000,
  })

  const reviewsQuery = useQuery({
    queryKey: ['fraud-reviews', reviewStatus],
    queryFn: () => fraudApi.getReviews(reviewStatus),
    refetchInterval: 15_000,
  })

  const modelsQuery = useQuery({ queryKey: ['fraud-models'], queryFn: fraudApi.getModels, refetchInterval: 30_000 })
  const policyQuery = useQuery({ queryKey: ['fraud-policy'], queryFn: fraudApi.getPolicy, refetchInterval: 30_000 })
  const dashboardQuery = useQuery({ queryKey: ['fraud-dashboard'], queryFn: fraudApi.getDashboard, refetchInterval: 15_000 })

  const transitionMutation = useMutation({
    mutationFn: ({ modelId, targetStatus }: { modelId: string; targetStatus: FraudModelStatus }) => fraudApi.transitionModel(modelId, targetStatus),
    onSuccess: async () => {
      await queryClient.invalidateQueries({ queryKey: ['fraud-models'] })
      message.success('Đã cập nhật vòng đời mô hình.')
    },
    onError: (error) => message.error(errorMessage(error, 'Không thể chuyển trạng thái mô hình.')),
  })

  const killSwitchMutation = useMutation({
    mutationFn: fraudApi.setKillSwitch,
    onSuccess: async () => {
      await queryClient.invalidateQueries({ queryKey: ['fraud-policy'] })
      message.success('Đã cập nhật chế độ dừng khẩn cấp.')
    },
    onError: (error) => message.error(errorMessage(error, 'Không thể cập nhật chế độ dừng khẩn cấp.')),
  })

  const reviewMutation = useMutation({
    mutationFn: ({ reviewId, request }: { reviewId: string; request: FraudReviewUpdateRequest }) =>
      fraudApi.updateReview(reviewId, request),
    onSuccess: async () => {
      await queryClient.invalidateQueries({ queryKey: ['fraud-reviews'] })
      message.success('Đã cập nhật hồ sơ kiểm duyệt.')
    },
    onError: (error) => message.error(errorMessage(error, 'Không thể cập nhật hồ sơ kiểm duyệt.')),
  })

  const evaluateMutation = useMutation({
    mutationFn: (request: FraudEvaluationRequest) => fraudApi.evaluate(request),
    onSuccess: () => message.success('Đánh giá gian lận thành công.'),
    onError: (error) => message.error(errorMessage(error, 'Đánh giá gian lận thất bại.')),
  })

  const submitEvaluate = (values: FraudFormValue) => {
    evaluateMutation.mutate({
      objectType: values.objectType,
      objectId: values.objectId,
      campaignId: values.campaignId || null,
      publisherId: values.publisherId || null,
      ipAddress: values.ipAddress || null,
      userAgent: values.userAgent || null,
      orderAmount: values.orderAmount ?? null,
      occurredAt: values.occurredAt.toISOString(),
      metadata: null,
    })
  }

  const ruleColumns: ColumnsType<FraudRuleSnapshot> = [
    {
      title: 'Quy tắc',
      dataIndex: 'name',
      render: (value: string, row) => (
        <Space direction="vertical" size={0}>
          <Typography.Text strong>{value}</Typography.Text>
          <Typography.Text type="secondary">{row.ruleId}</Typography.Text>
        </Space>
      ),
    },
    {
      title: 'Điều kiện',
      dataIndex: 'conditionExpression',
      ellipsis: true,
    },
    {
      title: 'Hành động',
      dataIndex: 'action',
      width: 160,
      render: (value: string) => displayLabel(fraudActionLabels, value),
    },
    {
      title: 'Rủi ro',
      dataIndex: 'riskScore',
      align: 'right',
      width: 100,
    },
    {
      title: 'Trạng thái',
      dataIndex: 'status',
      width: 120,
      render: (value: FraudRuleStatus) => <Tag color={ruleStatusColor[value]}>{displayLabel(fraudRuleStatusLabels, value)}</Tag>,
    },
    {
      title: 'Độ ưu tiên',
      dataIndex: 'priority',
      align: 'right',
      width: 100,
    },
  ]

  const reviewColumns: ColumnsType<FraudReviewCase> = [
    {
      title: 'Đối tượng',
      render: (_, row) => (
        <Space direction="vertical" size={0}>
          <Typography.Text strong>{displayLabel(objectTypeLabels, row.objectType)}</Typography.Text>
          <Typography.Text type="secondary" copyable>{row.objectId}</Typography.Text>
        </Space>
      ),
    },
    { title: 'Điểm rủi ro', dataIndex: 'riskScore', width: 110, align: 'right' },
    { title: 'Ưu tiên', dataIndex: 'priority', width: 100, render: (value: string) => <Tag color={value === 'Critical' ? 'red' : value === 'High' ? 'orange' : 'blue'}>{displayLabel(severityLabels, value)}</Tag> },
    { title: 'Trạng thái', dataIndex: 'status', width: 120, render: (value: string) => displayLabel(fraudReviewStatusLabels, value) },
    { title: 'Hạn xử lý', dataIndex: 'dueAt', width: 180, render: (value: string) => new Date(value).toLocaleString('vi-VN') },
    {
      title: 'Xử lý',
      width: 270,
      render: (_, row) => row.status === 'Resolved' ? <Tag>{displayLabel(fraudResolutionLabels, row.resolution)}</Tag> : (
        <Space wrap>
          <Button size="small" type="primary" onClick={() => reviewMutation.mutate({ reviewId: row.reviewId, request: { status: 'Resolved', resolution: 'Valid' } })}>Hợp lệ</Button>
          <Button size="small" danger onClick={() => reviewMutation.mutate({ reviewId: row.reviewId, request: { status: 'Resolved', resolution: 'Fraud' } })}>Gian lận</Button>
          <Button size="small" onClick={() => reviewMutation.mutate({ reviewId: row.reviewId, request: { status: 'Escalated' } })}>Chuyển cấp</Button>
        </Space>
      ),
    },
  ]

  const result = evaluateMutation.data as FraudEvaluationResponse | undefined

  const modelColumns: ColumnsType<FraudModelVersion> = [
    { title: 'Mô hình', render: (_, row) => <Space direction="vertical" size={0}><Typography.Text strong>{row.name} {row.version}</Typography.Text><Typography.Text type="secondary">{row.featureSchemaVersion}</Typography.Text></Space> },
    { title: 'Phạm vi dữ liệu', dataIndex: 'datasetScope', width: 140, render: (value: string) => <Tag color={value === 'affiliate-domain' ? 'green' : 'orange'}>{displayLabel(datasetScopeLabels, value)}</Tag> },
    { title: 'Gian lận / hợp lệ', width: 150, render: (_, row) => `${row.positiveCount} / ${row.negativeCount}` },
    { title: 'Trạng thái', dataIndex: 'status', width: 150, render: (value: FraudModelStatus) => <Tag color={value === 'Active' ? 'green' : value === 'Shadow' ? 'blue' : value === 'Canary' ? 'gold' : 'default'}>{displayLabel(fraudModelStatusLabels, value)}</Tag> },
    {
      title: 'Vòng đời', width: 250,
      render: (_, row) => (
        <Space wrap>
          {row.status === 'Candidate' ? <Button size="small" onClick={() => transitionMutation.mutate({ modelId: row.modelId, targetStatus: 'Shadow' })}>Chạy song song</Button> : null}
          {row.status === 'Shadow' && row.datasetScope === 'affiliate-domain' ? <Button size="small" onClick={() => transitionMutation.mutate({ modelId: row.modelId, targetStatus: 'Canary' })}>Thử nghiệm giới hạn</Button> : null}
          {row.status === 'Canary' ? <Button size="small" type="primary" onClick={() => transitionMutation.mutate({ modelId: row.modelId, targetStatus: 'Active' })}>Kích hoạt</Button> : null}
          {['Shadow', 'Canary', 'Active'].includes(row.status) ? <Button size="small" danger onClick={() => transitionMutation.mutate({ modelId: row.modelId, targetStatus: 'Retired' })}>Ngừng</Button> : null}
        </Space>
      ),
    },
  ]

  return (
    <>
      <div className="dashboard-toolbar">
        <div>
          <h1 className="page-title">Kiểm tra gian lận</h1>
          <p className="page-subtitle">Theo dõi cảnh báo, quản lý mô hình và kiểm tra rủi ro của lượt nhấp hoặc chuyển đổi.</p>
        </div>
        <Space wrap>
          {(alertsQuery.data?.length ?? 0) > 0 ? <Tag color="red">{alertsQuery.data?.length} cảnh báo nghiêm trọng</Tag> : null}
          <Tag color={healthQuery.data?.status === 'ok' ? 'green' : 'red'}>
            Dịch vụ kiểm tra: {healthQuery.data?.status === 'ok' ? 'sẵn sàng' : 'chưa rõ'}
          </Tag>
          <Button icon={<ReloadOutlined />} onClick={() => rulesQuery.refetch()} loading={rulesQuery.isFetching}>
            Tải lại quy tắc
          </Button>
        </Space>
      </div>

      <Row gutter={[16, 16]} style={{ marginTop: 16 }}>
        <Col xs={24} md={6}><Card><Statistic title="Đánh giá (24h)" value={dashboardQuery.data?.evaluations24h ?? 0} /></Card></Col>
        <Col xs={24} md={6}><Card><Statistic title="Tỷ lệ nghi ngờ" value={(dashboardQuery.data?.suspiciousRate24h ?? 0) * 100} precision={2} suffix="%" /></Card></Col>
        <Col xs={24} md={6}><Card><Statistic title="Hồ sơ quá hạn" value={dashboardQuery.data?.overdueReviews ?? 0} /></Card></Col>
        <Col xs={24} md={6}><Card><Statistic title="Độ lệch dự đoán (PSI)" value={dashboardQuery.data?.latestDrift?.psi ?? 0} precision={4} suffix={dashboardQuery.data?.latestDrift ? ` (${displayLabel(severityLabels, dashboardQuery.data.latestDrift.severity)})` : ''} /></Card></Col>
      </Row>

      <Card title="Danh sách mô hình học máy" style={{ marginTop: 16 }}>
        {modelsQuery.isError && <QueryError onRetry={() => modelsQuery.refetch()} />}
        <Table<FraudModelVersion> rowKey="modelId" columns={modelColumns} dataSource={modelsQuery.data ?? []} loading={modelsQuery.isLoading || transitionMutation.isPending} pagination={{ pageSize: 5 }} scroll={{ x: 900 }} />
      </Card>

      <Card title="Chính sách xử lý gian lận" style={{ marginTop: 16 }}>
        {policyQuery.isError && <QueryError onRetry={() => policyQuery.refetch()} />}
        <Descriptions bordered column={{ xs: 1, md: 3 }}>
          <Descriptions.Item label="Phiên bản chính sách">v{policyQuery.data?.version ?? '-'}</Descriptions.Item>
          <Descriptions.Item label="Ngưỡng kiểm duyệt / chặn">{policyQuery.data ? `${policyQuery.data.reviewThreshold} / ${policyQuery.data.blockThreshold}` : '-'}</Descriptions.Item>
          <Descriptions.Item label="Xử lý tự động">{policyQuery.data?.autoActionEnabled ? <Tag color="red">Đang bật</Tag> : <Tag>Chỉ kiểm duyệt</Tag>}</Descriptions.Item>
          <Descriptions.Item label="Dừng khẩn cấp">
            <Space>
              <Tag color={policyQuery.data?.killSwitchEnabled ? 'red' : 'green'}>{policyQuery.data?.killSwitchEnabled ? 'Đang bật' : 'Đang tắt'}</Tag>
              <Button size="small" disabled={!policyQuery.data} danger={!policyQuery.data?.killSwitchEnabled} loading={killSwitchMutation.isPending} onClick={() => killSwitchMutation.mutate(!policyQuery.data?.killSwitchEnabled)}>
                {policyQuery.data?.killSwitchEnabled ? 'Tắt' : 'Bật ngay'}
              </Button>
            </Space>
          </Descriptions.Item>
        </Descriptions>
      </Card>

      <Card title="Thử đánh giá" style={{ marginTop: 16 }}>
        <Form<FraudFormValue>
          form={form}
          layout="vertical"
          onFinish={submitEvaluate}
          initialValues={{
            objectType: 'conversion',
            occurredAt: dayjs(),
          }}
        >
          <div className="form-grid-2">
            <Form.Item label="Loại dữ liệu" name="objectType" rules={[{ required: true, message: 'Nhập loại dữ liệu' }]}>
              <Select options={[{ label: 'Chuyển đổi', value: 'conversion' }, { label: 'Lượt nhấp', value: 'click' }]} />
            </Form.Item>
            <Form.Item label="Mã dữ liệu" name="objectId" rules={[{ required: true, message: 'Nhập mã dữ liệu' }]}>
              <Input placeholder="00000000-0000-0000-0000-000000000000" />
            </Form.Item>
            <Form.Item label="Mã chiến dịch" name="campaignId">
              <Input />
            </Form.Item>
            <Form.Item label="Mã nhà phân phối" name="publisherId">
              <Input />
            </Form.Item>
            <Form.Item label="Địa chỉ IP" name="ipAddress">
              <Input placeholder="127.0.0.1" />
            </Form.Item>
            <Form.Item label="Giá trị đơn hàng" name="orderAmount">
              <InputNumber min={0} style={{ width: '100%' }} />
            </Form.Item>
          </div>
          <Form.Item label="Thông tin trình duyệt" name="userAgent">
            <Input />
          </Form.Item>
          <Form.Item label="Thời gian phát sinh" name="occurredAt" rules={[{ required: true, message: 'Chọn thời gian' }]}>
            <DatePicker showTime format="DD/MM/YYYY HH:mm" style={{ width: '100%' }} />
          </Form.Item>
          <Button type="primary" htmlType="submit" icon={<ExperimentOutlined />} loading={evaluateMutation.isPending}>
            Đánh giá gian lận
          </Button>
        </Form>
      </Card>

      {result ? (
        <Card title="Kết quả đánh giá" style={{ marginTop: 16 }}>
          <Descriptions bordered column={1}>
            <Descriptions.Item label="Kết luận">
              <Tag color={decisionColor[result.decision]}>{displayLabel(fraudDecisionLabels, result.decision)}</Tag>
            </Descriptions.Item>
            <Descriptions.Item label="Điểm rủi ro">{result.riskScore}</Descriptions.Item>
            <Descriptions.Item label="Quy tắc khớp">
              {result.matchedRules.length > 0 ? result.matchedRules.join(', ') : 'Không có'}
            </Descriptions.Item>
            <Descriptions.Item label="Lý do">{result.reason ?? '-'}</Descriptions.Item>
            <Descriptions.Item label="Hành động đề xuất">{displayLabel(fraudActionLabels, result.decisionAction)} (chính sách v{result.policyVersion ?? '-'})</Descriptions.Item>
            <Descriptions.Item label="Mô hình học máy">{result.modelVersion ? `${result.modelVersion} / ${displayLabel(scoringModeLabels, result.scoringMode)} / xác suất: ${result.mlProbability?.toFixed(4) ?? '—'}` : 'Chỉ dùng quy tắc'}</Descriptions.Item>
          </Descriptions>
        </Card>
      ) : null}

      <Card title={<Space><SafetyCertificateOutlined /> Quy tắc gian lận</Space>} style={{ marginTop: 16 }}>
        {rulesQuery.isError && <QueryError onRetry={() => rulesQuery.refetch()} />}
        <Table<FraudRuleSnapshot>
          rowKey="ruleId"
          columns={ruleColumns}
          dataSource={rulesQuery.data ?? []}
          loading={rulesQuery.isLoading || rulesQuery.isFetching}
          pagination={{ pageSize: 8 }}
          scroll={{ x: 1000 }}
        />
      </Card>

      <Card
        title="Hàng đợi kiểm duyệt"
        extra={(
          <Select<FraudReviewStatus>
            allowClear
            placeholder="Tất cả trạng thái"
            style={{ width: 180 }}
            value={reviewStatus}
            onChange={setReviewStatus}
            options={['Open', 'Assigned', 'Escalated', 'Resolved'].map((value) => ({ value, label: displayLabel(fraudReviewStatusLabels, value) }))}
          />
        )}
        style={{ marginTop: 16 }}
      >
        {reviewsQuery.isError && <QueryError onRetry={() => reviewsQuery.refetch()} />}
        <Table<FraudReviewCase>
          rowKey="reviewId"
          columns={reviewColumns}
          dataSource={reviewsQuery.data ?? []}
          loading={reviewsQuery.isLoading || reviewsQuery.isFetching || reviewMutation.isPending}
          pagination={{ pageSize: 10 }}
          scroll={{ x: 1000 }}
          expandable={{
            expandedRowRender: (item) => (
              <Descriptions bordered size="small" column={1}>
                <Descriptions.Item label="Mã đánh giá">{item.evaluationId}</Descriptions.Item>
                <Descriptions.Item label="Bằng chứng / giải thích">
                  <Typography.Text code style={{ whiteSpace: 'pre-wrap' }}>
                    {item.evidence ? JSON.stringify(item.evidence, null, 2) : 'Chưa có'}
                  </Typography.Text>
                </Descriptions.Item>
                <Descriptions.Item label="Ghi chú">{item.note ?? '-'}</Descriptions.Item>
              </Descriptions>
            ),
          }}
        />
      </Card>
    </>
  )
}
