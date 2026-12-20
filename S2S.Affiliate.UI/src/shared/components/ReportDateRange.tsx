import { DatePicker } from 'antd'
import dayjs, { type Dayjs } from 'dayjs'
import utc from 'dayjs/plugin/utc'

dayjs.extend(utc)

export type DateRange = [Dayjs, Dayjs]

// Các kỳ nhanh tính cả hôm nay nên 7 ngày bắt đầu từ hôm nay trừ 6 ngày.
export function ReportDateRange({ value, onChange, utcDates = false }: { value: DateRange; onChange: (range: DateRange) => void; utcDates?: boolean }) {
  const today = () => utcDates ? dayjs.utc() : dayjs()
  return (
    <DatePicker.RangePicker
      className="report-date-range"
      value={value}
      format="DD/MM/YYYY"
      placeholder={['Từ ngày', 'Đến ngày']}
      allowClear={false}
      presets={[
        { label: 'Hôm nay', value: () => [today(), today()] },
        { label: '7 ngày qua', value: () => [today().subtract(6, 'day'), today()] },
        { label: '30 ngày qua', value: () => [today().subtract(29, 'day'), today()] },
        { label: 'Tháng này', value: () => [today().startOf('month'), today()] },
        { label: 'Tháng trước', value: () => [today().subtract(1, 'month').startOf('month'), today().subtract(1, 'month').endOf('month')] },
      ]}
      onChange={(range) => {
        if (range?.[0] && range[1]) onChange([range[0], range[1]])
      }}
    />
  )
}
