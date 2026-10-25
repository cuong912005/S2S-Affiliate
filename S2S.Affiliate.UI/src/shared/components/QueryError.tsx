import { Alert, Button } from 'antd'

export function QueryError({ onRetry, description = 'Vui lòng thử lại. Nếu lỗi tiếp tục xảy ra, hãy kiểm tra kết nối của bạn.' }: {
  onRetry: () => unknown
  description?: string
}) {
  return <Alert className="query-error" type="error" showIcon title="Không thể tải dữ liệu" description={description} action={<Button onClick={() => onRetry()}>Thử lại</Button>} />
}
