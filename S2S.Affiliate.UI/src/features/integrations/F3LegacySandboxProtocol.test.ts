import { expect, it } from 'vitest'
import type { SandboxPayload } from '../../api/integrationsApi'
import { legacySandboxPayload, signSandboxPayload } from './legacySandboxProtocol'

const payload: SandboxPayload = { clickId: 'click-1', orderId: 'order-1', orderAmount: 123.45, currency: 'vnd', status: 'SUCCESS',
  convertedAt: '2026-11-01T00:00:00Z', signature: '', timestamp: 1793491200, metadataJson: null }

// Khóa vector chữ ký chuẩn để giao diện và giao thức legacy không lệch định dạng tiền hoặc thứ tự trường.
it('preserves deployed legacy and extended canonical vectors', () => {
  expect(legacySandboxPayload(payload)).toBe('click-1|order-1|123.45|VND|success|1793491200')
  expect(legacySandboxPayload({ ...payload, items: [{ sku: 'sku', name: 'item', category: 'category', quantity: 2, unitPrice: 10.5, discountAmount: 1.25, currency: 'vnd' }] }))
    .toBe('click-1|order-1|123.45|VND|success|1793491200|||||1||,sku,item,category,2,10.5,1.25,VND')
  expect(legacySandboxPayload({ ...payload, orderAmount: 100 })).toContain('|100|')
  expect(() => legacySandboxPayload({ ...payload, orderAmount: 1.005 })).toThrow('2 chữ số thập phân')
})

it('signs through WebCrypto without sending the secret to an API', async () => {
  const signed = await signSandboxPayload(payload, 'test-secret')
  expect(signed.signature).toBe('84839163c30e0b41949f9e94d8dd0cd32a20f76319e4a09138bff7c292114d29')
  expect(signed.orderId).toBe(payload.orderId)
  expect(payload.signature).toBe('')
})
