import { ExperimentOutlined, ReloadOutlined, SafetyCertificateOutlined } from '@ant-design/icons'
import { useMutation, useQuery } from '@tanstack/react-query'
import { App, Button, Card, DatePicker, Descriptions, Form, Input, InputNumber, Space, Table, Tag, Typography } from 'antd'
import type { ColumnsType } from 'antd/es/table'
import dayjs, { type Dayjs } from 'dayjs'

import { fraudApi, type FraudDecision, type FraudEvaluationRequest, type FraudEvaluationResponse, type FraudRuleSnapshot, type FraudRuleStatus } from '../../api/fraudApi'
import { displayLabel, fraudDecisionLabels, fraudRuleStatusLabels } from '../../shared/constants/displayLabels'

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

  const rulesQuery = useQuery({
    queryKey: ['fraud-rules'],
    queryFn: fraudApi.getRules,
  })

  const healthQuery = useQuery({
    queryKey: ['fraud-health'],
    queryFn: fraudApi.health,
    retry: false,
  })

  const evaluateMutation = useMutation({
    mutationFn: (request: FraudEvaluationRequest) => fraudApi.evaluate(request),
    onSuccess: () => message.success('Đánh giá gian lận thành công.'),
    onError: (error) => message.error(error instanceof Error ? error.message : 'Đánh giá gian lận thất bại.'),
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

  const result = evaluateMutation.data as FraudEvaluationResponse | undefined

  return (
    <>
      <div className="dashboard-toolbar">
        <div>
          <h1 className="page-title">Kiểm tra gian lận</h1>
          <p className="page-subtitle">Xem quy tắc gian lận hiện có và thử đánh giá click/chuyển đổi bằng Fraud API.</p>
        </div>
        <Space wrap>
          <Tag color={healthQuery.data?.status === 'ok' ? 'green' : 'red'}>
            Fraud API: {healthQuery.data?.status === 'ok' ? 'sẵn sàng' : 'chưa rõ'}
          </Tag>
          <Button icon={<ReloadOutlined />} onClick={() => rulesQuery.refetch()} loading={rulesQuery.isFetching}>
            Tải lại quy tắc
          </Button>
        </Space>
      </div>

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
              <Input placeholder="conversion" />
            </Form.Item>
            <Form.Item label="Mã dữ liệu" name="objectId" rules={[{ required: true, message: 'Nhập mã dữ liệu' }]}>
              <Input placeholder="00000000-0000-0000-0000-000000000000" />
            </Form.Item>
            <Form.Item label="Campaign ID" name="campaignId">
              <Input />
            </Form.Item>
            <Form.Item label="Publisher ID" name="publisherId">
              <Input />
            </Form.Item>
            <Form.Item label="IP address" name="ipAddress">
              <Input placeholder="127.0.0.1" />
            </Form.Item>
            <Form.Item label="Giá trị đơn hàng" name="orderAmount">
              <InputNumber min={0} style={{ width: '100%' }} />
            </Form.Item>
          </div>
          <Form.Item label="User agent" name="userAgent">
            <Input />
          </Form.Item>
          <Form.Item label="Thời gian phát sinh" name="occurredAt" rules={[{ required: true, message: 'Chọn thời gian' }]}>
            <DatePicker showTime style={{ width: '100%' }} />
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
          </Descriptions>
        </Card>
      ) : null}

      <Card title={<Space><SafetyCertificateOutlined /> Quy tắc gian lận</Space>} style={{ marginTop: 16 }}>
        <Table<FraudRuleSnapshot>
          rowKey="ruleId"
          columns={ruleColumns}
          dataSource={rulesQuery.data ?? []}
          loading={rulesQuery.isLoading || rulesQuery.isFetching}
          pagination={{ pageSize: 8 }}
          scroll={{ x: 1000 }}
        />
      </Card>
    </>
  )
}
