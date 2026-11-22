import { describe, expect, it } from 'vitest'
import { ensureApiSuccess, unwrapApiResponse } from './apiResponse'

// Phân biệt lệnh thành công không có dữ liệu với truy vấn thành công nhưng thiếu dữ liệu.
describe('phản hồi API cho thao tác giao diện', () => {
  it('chấp nhận thao tác thành công không trả dữ liệu', () => {
    expect(() => ensureApiSuccess({ success: true, data: null })).not.toThrow()
  })
  it('vẫn từ chối phản hồi đọc thiếu dữ liệu', () => {
    expect(() => unwrapApiResponse({ success: true, data: null }, 'Thiếu dữ liệu.')).toThrow('Thiếu dữ liệu.')
  })
  it('không coi phản hồi thất bại là thành công', () => {
    expect(() => ensureApiSuccess({ success: false, data: null, message: 'Đã khóa.' })).toThrow('Đã khóa.')
  })
})
