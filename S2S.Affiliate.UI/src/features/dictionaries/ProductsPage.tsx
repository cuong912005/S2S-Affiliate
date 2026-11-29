import { Form, Input, InputNumber, Typography } from 'antd'

import { productsApi, type ProductRequest, type ProductView } from '../../api/dictionariesApi'
import { DictionaryPage } from './DictionaryPage'

const optional = (value?: string | null) => value?.trim() || null
const money = (value: number, currency: string) => `${value.toLocaleString('vi-VN')} ${currency}`
const urlRules = [{ type: 'url' as const, message: 'Nhập URL hợp lệ bắt đầu bằng http:// hoặc https://.', pattern: /^https?:\/\// }]

export function ProductsPage() {
  return <DictionaryPage<ProductRequest, ProductView>
    resource="products" title="Danh mục sản phẩm" singular="sản phẩm" searchPlaceholder="Tìm theo SKU, tên hoặc nhóm sản phẩm"
    api={productsApi} defaults={{ sku: '', name: '', unitPrice: 0, currency: 'VND', isActive: true }}
    toRequest={(v) => ({ sku: v.sku.trim(), name: v.name.trim(), description: optional(v.description), category: optional(v.category), unitPrice: v.unitPrice, currency: v.currency.trim().toUpperCase(), imageUrl: optional(v.imageUrl), productUrl: optional(v.productUrl), isActive: v.isActive })}
    columns={[
      { title: 'SKU', dataIndex: 'sku', width: 150 },
      { title: 'Sản phẩm', dataIndex: 'name', width: 220 },
      { title: 'Nhóm sản phẩm', dataIndex: 'category', render: (value) => value || '—' },
      { title: 'Đơn giá', key: 'price', width: 180, render: (_, row) => money(row.unitPrice, row.currency) },
    ]}
    details={(row) => [
      { key: 'sku', label: 'SKU', children: row.sku },
      { key: 'name', label: 'Tên sản phẩm', children: row.name },
      { key: 'category', label: 'Nhóm sản phẩm', children: row.category || '—' },
      { key: 'price', label: 'Đơn giá', children: money(row.unitPrice, row.currency) },
      { key: 'description', label: 'Mô tả', children: row.description || '—' },
      { key: 'image', label: 'URL hình ảnh', children: row.imageUrl ? <Typography.Link href={row.imageUrl} target="_blank" rel="noreferrer">{row.imageUrl}</Typography.Link> : '—' },
      { key: 'url', label: 'URL sản phẩm', children: row.productUrl ? <Typography.Link href={row.productUrl} target="_blank" rel="noreferrer">{row.productUrl}</Typography.Link> : '—' },
    ]}
    fields={<>
      <Form.Item name="sku" label="SKU" rules={[{ required: true, whitespace: true, message: 'Nhập mã SKU.' }, { max: 100 }]}><Input maxLength={100} /></Form.Item>
      <Form.Item name="name" label="Tên sản phẩm" rules={[{ required: true, whitespace: true, message: 'Nhập tên sản phẩm.' }, { max: 250 }]}><Input maxLength={250} /></Form.Item>
      <Form.Item name="category" label="Nhóm sản phẩm"><Input maxLength={150} /></Form.Item>
      <Form.Item name="unitPrice" label="Đơn giá" rules={[{ required: true, message: 'Nhập đơn giá.' }, { type: 'number', min: 0 }]}><InputNumber min={0} precision={2} style={{ width: '100%' }} /></Form.Item>
      <Form.Item name="currency" label="Tiền tệ" rules={[{ required: true, whitespace: true, message: 'Nhập mã tiền tệ.' }, { pattern: /^\s*[A-Za-z]{3,10}\s*$/, message: 'Mã tiền tệ gồm 3–10 chữ cái, ví dụ VND hoặc USD.' }]}><Input maxLength={10} /></Form.Item>
      <Form.Item name="description" label="Mô tả"><Input.TextArea maxLength={2000} rows={3} showCount /></Form.Item>
      <Form.Item name="imageUrl" label="URL hình ảnh" rules={urlRules}><Input maxLength={1000} placeholder="https://..." /></Form.Item>
      <Form.Item name="productUrl" label="URL sản phẩm" rules={urlRules}><Input maxLength={1000} placeholder="https://..." /></Form.Item>
    </>}
  />
}
