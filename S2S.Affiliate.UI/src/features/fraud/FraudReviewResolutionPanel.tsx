import { useRef, useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { Alert, App, Button, Input, Modal, Select, Space, Tag } from 'antd'
import { fraudApi, type FraudReviewCase, type FraudReviewResolution } from '../../api/fraudApi'
import { conversionsApi } from '../../api/conversionsApi'
import { useAuth } from '../../auth/useAuth'
import { errorMessage } from '../../shared/utils/errors'

const labels = { Pending: 'Chờ Core xử lý', Applied: 'Core đã phục hồi về chờ duyệt', Conflict: 'Core từ chối do dữ liệu thay đổi', ManualAction: 'Cần xử lý thủ công', Rejected: 'Core không chấp nhận quyết định' }
// Theo dõi xác nhận Core riêng với kết luận review vì quyền hoặc dữ liệu có thể xung đột khi áp dụng.
export function FraudReviewResolutionPanel({ review }: { review: FraudReviewCase }) {
  const { hasAnyPermission } = useAuth()
  const { message } = App.useApp()
  const cache = useQueryClient()
  const [open, setOpen] = useState(false)
  const [resolution, setResolution] = useState<FraudReviewResolution>('Valid')
  const [action, setAction] = useState<'RecordOnly' | 'Reopen'>('RecordOnly')
  const [note, setNote] = useState('')
  const retry = useRef<{ hash: string; key: string } | undefined>(undefined)
  const conversion = useQuery({ queryKey: ['fraud-review-conversion', review.objectId], queryFn: () => conversionsApi.getById(review.objectId), enabled: open && review.objectType === 'Conversion' && hasAnyPermission(['conversions.reopen']) })
  const application = useQuery({ queryKey: ['fraud-review-application', review.reviewId], queryFn: () => fraudApi.getReviewApplication(review.reviewId), enabled: review.status === 'Resolved', retry: false, refetchInterval: q => q.state.data?.applicationStatus === 'Pending' ? 5000 : false })
  const save = useMutation({ mutationFn: async () => {
    const body = { resolution, action, note, expectedUpdatedAt: review.updatedAt ?? review.createdAt, expectedConversionVersion: action === 'Reopen' ? conversion.data?.rowVersion : undefined }
    const hash = JSON.stringify(body)
    if (retry.current?.hash !== hash) retry.current = { hash, key: crypto.randomUUID() }
    return fraudApi.resolveReview(review.reviewId, { ...body, idempotencyKey: retry.current.key })
  }, onSuccess: async () => { setOpen(false); await cache.invalidateQueries({ queryKey: ['fraud-reviews'] }); await application.refetch(); message.success('Đã lưu quyết định; theo dõi tình trạng áp dụng từ Core.') }, onError: e => message.error(errorMessage(e, 'Không lưu được quyết định. Tải lại hồ sơ nếu có xung đột.')) })
  if (review.status === 'Resolved') return <Space orientation="vertical"><Tag>{review.resolution}</Tag>{application.data ? <Tag color={application.data.applicationStatus === 'Applied' ? 'green' : 'orange'}>{labels[application.data.applicationStatus]}</Tag> : <span>Chưa có xác nhận áp dụng từ Core</span>}<a href={`/disputes?conversionId=${review.objectId}`}>Xem khiếu nại liên quan</a></Space>
  if (!hasAnyPermission(['fraud-reviews.resolve'])) return null
  return <><Button size="small" onClick={() => setOpen(true)}>Kết luận và theo dõi áp dụng</Button><Modal title="Kết luận kiểm duyệt" open={open} onCancel={() => setOpen(false)} onOk={() => save.mutate()} confirmLoading={save.isPending} okButtonProps={{ disabled: !note.trim() || (action === 'Reopen' && !conversion.data?.rowVersion) }}>
    <Space orientation="vertical" style={{ width: '100%' }}>
      <Alert type="info" title="Phục hồi chỉ đưa đơn bị từ chối/gian lận về chờ duyệt. Đơn đã vào hóa đơn cần xử lý thủ công." />
      <Select aria-label="Kết luận fraud" value={resolution} onChange={v => { setResolution(v); if (v !== 'Valid') setAction('RecordOnly') }} options={[{ value: 'Valid', label: 'Hợp lệ' }, { value: 'Fraud', label: 'Gian lận' }, { value: 'Inconclusive', label: 'Chưa đủ căn cứ' }]} />
      <Select aria-label="Áp dụng Core" value={action} onChange={setAction} options={[{ value: 'RecordOnly', label: 'Ghi kết luận, chưa sửa đơn' }, ...(resolution === 'Valid' && review.objectType === 'Conversion' && hasAnyPermission(['conversions.reopen']) ? [{ value: 'Reopen', label: 'Đề nghị phục hồi về chờ duyệt' }] : [])]} />
      <Input.TextArea aria-label="Lý do kết luận fraud" value={note} onChange={e => setNote(e.target.value)} maxLength={2000} />
    </Space>
  </Modal></>
}
