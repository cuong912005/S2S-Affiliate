import { errorMessage } from '../../shared/utils/errors'
import { BellOutlined, UndoOutlined } from '@ant-design/icons'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { App, Button, Card, Select, Space, Switch, Table, Tag, Typography } from 'antd'

import { notificationApi, type NotificationRule } from '../../api/notificationApi'
import { QueryError } from '../../shared/components/QueryError'

// Dùng catalog server để cấu hình chỉ chứa mức độ và điều kiện được hệ thống cho phép.
export function NotificationRulesCard() {
  const { message } = App.useApp()
  const queryClient = useQueryClient()
  const rulesQuery = useQuery({ queryKey: ['notification-rules'], queryFn: notificationApi.getRules })
  const catalogQuery = useQuery({ queryKey: ['notification-rule-catalog'], queryFn: notificationApi.getRuleCatalog })
  const saveMutation = useMutation({
    mutationFn: notificationApi.saveRule,
    onSuccess: async () => {
      message.success('Đã lưu quy tắc thông báo.')
      await queryClient.invalidateQueries({ queryKey: ['notification-rules'] })
    },
    onError: (error) => message.error(errorMessage(error, 'Không thể lưu quy tắc.')),
  })
  const resetMutation = useMutation({
    mutationFn: notificationApi.resetRule,
    onSuccess: async () => {
      message.success('Đã khôi phục quy tắc mặc định.')
      await queryClient.invalidateQueries({ queryKey: ['notification-rules'] })
    },
    onError: (error) => message.error(errorMessage(error, 'Không thể khôi phục quy tắc.')),
  })

  const labels = new Map(catalogQuery.data?.map((item) => [item.scopeKey, item.displayName]))
  const update = (rule: NotificationRule, changes: Partial<NotificationRule>) =>
    saveMutation.mutate({ ...rule, ...changes, isDefault: false })

  return (
    <Card
      title={<Space><BellOutlined />Quy tắc nhận thông báo</Space>}
      loading={rulesQuery.isLoading || catalogQuery.isLoading}
    >
      <Typography.Paragraph type="secondary">
        Tắt thông báo tức thời sẽ ẩn cửa sổ thông báo; bạn vẫn có thể xem trong danh sách thông báo. Thông báo bảo mật bắt buộc không thể tắt.
      </Typography.Paragraph>
      {(rulesQuery.isError || catalogQuery.isError) && <QueryError onRetry={() => { void rulesQuery.refetch(); void catalogQuery.refetch() }} />}
      <Table
        rowKey={(rule) => `${rule.scopeType}:${rule.scopeKey}`}
        pagination={false}
        scroll={{ x: 680 }}
        dataSource={rulesQuery.data ?? []}
        columns={[
          {
            title: 'Nhóm',
            render: (_, rule) => <Space>{labels.get(rule.scopeKey) ?? rule.scopeKey}{rule.isDefault && <Tag>Mặc định</Tag>}{rule.mandatory && <Tag color="red">Bắt buộc</Tag>}</Space>,
          },
          {
            title: 'Trong ứng dụng',
            width: 90,
            render: (_, rule) => <Switch checked={rule.inAppEnabled} disabled={rule.mandatory} onChange={(checked) => update(rule, { inAppEnabled: checked, realtimeEnabled: checked ? rule.realtimeEnabled : false })} />,
          },
          {
            title: 'Thông báo tức thời',
            width: 100,
            render: (_, rule) => <Switch checked={rule.realtimeEnabled} disabled={rule.mandatory || !rule.inAppEnabled} onChange={(checked) => update(rule, { realtimeEnabled: checked })} />,
          },
          {
            title: 'Mức tối thiểu',
            width: 150,
            render: (_, rule) => <Select value={rule.minimumSeverity} disabled={rule.mandatory} style={{ width: 130 }} onChange={(value) => update(rule, { minimumSeverity: value })} options={[{ value: 'info', label: 'Thông tin' }, { value: 'warning', label: 'Cảnh báo' }, { value: 'critical', label: 'Nghiêm trọng' }]} />,
          },
          {
            title: '',
            width: 70,
            render: (_, rule) => <Button aria-label="Khôi phục mặc định" type="text" icon={<UndoOutlined />} disabled={rule.isDefault || rule.mandatory} onClick={() => resetMutation.mutate(rule)} />,
          },
        ]}
      />
    </Card>
  )
}
