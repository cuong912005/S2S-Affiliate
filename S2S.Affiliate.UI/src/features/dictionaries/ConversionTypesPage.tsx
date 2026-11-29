import { Form, Input, InputNumber } from 'antd'

import { conversionTypesApi, type ConversionTypeRequest, type ConversionTypeView } from '../../api/dictionariesApi'
import { DictionaryPage } from './DictionaryPage'

export function ConversionTypesPage() {
  return <DictionaryPage<ConversionTypeRequest, ConversionTypeView>
    resource="conversion-types" title="Loại chuyển đổi" singular="loại chuyển đổi" searchPlaceholder="Tìm theo mã, tên hoặc nhóm chuyển đổi"
    api={conversionTypesApi} defaults={{ code: '', name: '', category: '', attributionWindowDays: 30, defaultValue: null, currency: null, isActive: true }}
    toRequest={(v) => ({ code: v.code.trim().toLowerCase(), name: v.name.trim(), description: v.description?.trim() || null, category: v.category.trim(), attributionWindowDays: v.attributionWindowDays, defaultValue: v.defaultValue ?? null, currency: v.currency?.trim().toUpperCase() || null, isActive: v.isActive })}
    columns={[
      { title: 'Mã', dataIndex: 'code', width: 140 },
      { title: 'Loại chuyển đổi', dataIndex: 'name', width: 220 },
      { title: 'Nhóm', dataIndex: 'category' },
      { title: 'Cửa sổ ghi nhận', dataIndex: 'attributionWindowDays', render: (value) => `${value} ngày` },
    ]}
    details={(row) => [
      { key: 'code', label: 'Mã', children: row.code },
      { key: 'name', label: 'Tên loại chuyển đổi', children: row.name },
      { key: 'category', label: 'Nhóm chuyển đổi', children: row.category },
      { key: 'window', label: 'Cửa sổ ghi nhận', children: `${row.attributionWindowDays} ngày` },
      { key: 'value', label: 'Giá trị mặc định', children: row.defaultValue == null ? '—' : row.defaultValue.toLocaleString('vi-VN') },
      { key: 'currency', label: 'Tiền tệ', children: row.currency || '—' },
      { key: 'description', label: 'Mô tả', children: row.description || '—' },
    ]}
    fields={<>
      <Form.Item name="code" label="Mã loại chuyển đổi" rules={[{ required: true, whitespace: true, message: 'Nhập mã loại chuyển đổi.' }, { max: 80 }]}><Input maxLength={80} /></Form.Item>
      <Form.Item name="name" label="Tên loại chuyển đổi" rules={[{ required: true, whitespace: true, message: 'Nhập tên loại chuyển đổi.' }, { max: 200 }]}><Input maxLength={200} /></Form.Item>
      <Form.Item name="category" label="Nhóm chuyển đổi" rules={[{ required: true, whitespace: true, message: 'Nhập nhóm chuyển đổi.' }, { max: 80 }]}><Input maxLength={80} placeholder="Ví dụ: Mua hàng, Đăng ký" /></Form.Item>
      <Form.Item name="attributionWindowDays" label="Cửa sổ ghi nhận (ngày)" rules={[{ required: true, message: 'Nhập số ngày ghi nhận.' }, { type: 'integer', min: 1, max: 365, message: 'Nhập số nguyên từ 1 đến 365.' }]}><InputNumber min={1} max={365} precision={0} style={{ width: '100%' }} /></Form.Item>
      <Form.Item name="defaultValue" label="Giá trị mặc định" rules={[{ type: 'number', min: 0, message: 'Giá trị không được âm.' }]}><InputNumber min={0} precision={2} style={{ width: '100%' }} placeholder="Không bắt buộc" /></Form.Item>
      <Form.Item name="currency" label="Tiền tệ" rules={[{ pattern: /^[A-Za-z]{3,10}$/, message: 'Mã tiền tệ gồm 3–10 chữ cái, ví dụ VND hoặc USD.' }]}><Input maxLength={10} placeholder="Không bắt buộc" /></Form.Item>
      <Form.Item name="description" label="Mô tả"><Input.TextArea maxLength={1000} rows={3} showCount /></Form.Item>
    </>}
  />
}
