import type { SandboxPayload } from '../../api/integrationsApi'

const amount = (value: number) => {
  if (!Number.isFinite(value) || Math.abs(value * 100 - Math.round(value * 100)) > 0.00001)
    throw new Error('Công cụ ký trên trang hỗ trợ số tiền tối đa 2 chữ số thập phân; dùng SDK để ký giá trị có độ chính xác cao hơn.')
  return value.toFixed(2).replace(/\.?0+$/, '') || '0'
}

// Giữ payload legacy khi không có trường mở rộng để chữ ký tương thích các đối tác đang triển khai.
export function legacySandboxPayload(request: SandboxPayload): string {
  const legacy = [request.clickId, request.orderId, amount(request.orderAmount), request.currency.toUpperCase(), request.status.toLowerCase(), request.timestamp].join('|')
  if (!request.conversionTypeId && !request.productId && !request.productSku?.trim() && !request.productName?.trim() &&
    (request.quantity ?? 1) === 1 && request.unitPrice == null && !request.items?.length) return legacy
  const extended = [legacy, request.conversionTypeId, request.productId, request.productSku?.trim(), request.productName?.trim(), request.quantity ?? 1,
    request.unitPrice == null ? '' : amount(request.unitPrice)].join('|')
  if (!request.items?.length) return extended
  return extended + '|' + request.items.map(item => [item.productId, item.sku?.trim(), item.name?.trim(), item.category?.trim(), item.quantity,
    amount(item.unitPrice), amount(item.discountAmount ?? 0), item.currency?.trim().toUpperCase()].join(',')).join(';')
}

// Ký ngay trong trình duyệt để secret thử không phải gửi tới một API ký trung gian.
export async function signSandboxPayload(request: SandboxPayload, secret: string): Promise<SandboxPayload> {
  if (!secret.trim()) throw new Error('Nhập secret sandbox trước khi ký.')
  const encoder = new TextEncoder()
  const key = await crypto.subtle.importKey('raw', encoder.encode(secret), { name: 'HMAC', hash: 'SHA-256' }, false, ['sign'])
  const bytes = new Uint8Array(await crypto.subtle.sign('HMAC', key, encoder.encode(legacySandboxPayload(request))))
  return { ...request, signature: Array.from(bytes, byte => byte.toString(16).padStart(2, '0')).join('') }
}

export function newSandboxPayload(clickId: string): SandboxPayload {
  return { clickId, orderId: `test-${crypto.randomUUID()}`, orderAmount: 100, currency: 'VND', status: 'success',
    convertedAt: new Date().toISOString(), signature: '', timestamp: Math.floor(Date.now() / 1000), metadataJson: null }
}
