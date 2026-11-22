import { AxiosError } from 'axios'
import { describe, expect, it } from 'vitest'
import { errorMessage, localizedApiMessage } from './errors'

// Lỗi xung đột phải nói rõ chưa lưu để người dùng không nhầm thao tác thất bại là thành công.
describe('thông báo lỗi giao diện', () => {
  it('giải thích xung đột phiên bản mà không báo lưu thành công', () => {
    const error = new AxiosError('Conflict')
    error.response = { status: 409, data: { errorCode: 'concurrency_conflict' } } as NonNullable<AxiosError['response']>
    expect(errorMessage(error, 'Lưu thất bại.')).toContain('Thay đổi của bạn chưa được lưu')
    expect(localizedApiMessage('row_version_required', null, 'Lỗi.')).toContain('tải lại dữ liệu')
  })
  it('dịch lỗi kết nối mặc định của trình duyệt', () => {
    expect(errorMessage(new AxiosError('Network Error'), 'Tải thất bại.')).toContain('Không thể kết nối')
  })
  it('hiển thị lỗi nghiệp vụ tiếng Việt và thay thế lỗi tiếng Anh', () => {
    expect(localizedApiMessage('invalid_report_range', 'Invalid date range', 'Lỗi.')).toContain('Ngày kết thúc')
    expect(localizedApiMessage(null, 'Không đủ số dư.', 'Lỗi.')).toBe('Không đủ số dư.')
    expect(localizedApiMessage(null, 'Internal server error', 'Không thể tải báo cáo.')).toBe('Không thể tải báo cáo.')
  })
})
