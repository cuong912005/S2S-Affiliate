import { Alert, Button } from 'antd'

// Cho phép retry ngay tại vùng lỗi để không phải tải lại các phần khác của màn hình.
export function QueryError({ onRetry, description = 'Vui lòng thử lại. Nếu lỗi tiếp tục xảy ra, hãy kiểm tra kết nối của bạn.' }: {
  onRetry: () => unknown
  description?: string
}) {
  return <Alert className="query-error" type="error" showIcon title="Không thể tải dữ liệu" description={description} action={<Button onClick={() => onRetry()}>Thử lại</Button>} />
}
