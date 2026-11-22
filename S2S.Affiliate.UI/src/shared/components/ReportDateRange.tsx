import { DatePicker } from 'antd'
import dayjs, { type Dayjs } from 'dayjs'

export type DateRange = [Dayjs, Dayjs]

// Các kỳ nhanh tính cả hôm nay nên 7 ngày bắt đầu từ hôm nay trừ 6 ngày.
export function ReportDateRange({ value, onChange }: { value: DateRange; onChange: (range: DateRange) => void }) {
  return (
    <DatePicker.RangePicker
      className="report-date-range"
      value={value}
      format="DD/MM/YYYY"
      placeholder={['Từ ngày', 'Đến ngày']}
      allowClear={false}
      presets={[
        { label: 'Hôm nay', value: () => [dayjs(), dayjs()] },
        { label: '7 ngày qua', value: () => [dayjs().subtract(6, 'day'), dayjs()] },
        { label: '30 ngày qua', value: () => [dayjs().subtract(29, 'day'), dayjs()] },
        { label: 'Tháng này', value: () => [dayjs().startOf('month'), dayjs()] },
        { label: 'Tháng trước', value: () => [dayjs().subtract(1, 'month').startOf('month'), dayjs().subtract(1, 'month').endOf('month')] },
      ]}
      onChange={(range) => {
        if (range?.[0] && range[1]) onChange([range[0], range[1]])
      }}
    />
  )
}
