import { ArrowDownOutlined, ArrowUpOutlined } from '@ant-design/icons'
import { Card, Statistic } from 'antd'
import type { ReactNode } from 'react'

import { formatNumber, percentChange } from '../utils/format'

export type MetricCardProps = {
  title: string
  value: number
  icon?: ReactNode
  suffix?: string
  precision?: number
  hint?: string
  previous?: number
  lowerIsBetter?: boolean
  tone?: 'teal' | 'blue' | 'amber' | 'violet'
}

// Chiều tăng tốt hay xấu tùy chỉ số; điểm gian lận giảm được xem là cải thiện.
export function MetricCard({ title, value, icon, suffix, precision = 0, hint, previous, lowerIsBetter, tone = 'teal' }: MetricCardProps) {
  const change = previous === undefined ? undefined : percentChange(value, previous)
  const positive = change !== null && change !== undefined && (lowerIsBetter ? change <= 0 : change >= 0)
  return (
    <Card className={`metric-card metric-${tone}`}>
      <div className="metric-heading"><span>{title}</span>{icon && <span className="metric-icon">{icon}</span>}</div>
      <Statistic value={value} suffix={suffix} formatter={() => formatNumber(value, precision)} />
      {previous !== undefined ? (
        <div className={`metric-change ${change === null ? '' : positive ? 'is-positive' : 'is-negative'}`}>
          {change === null ? 'Phát sinh mới so với kỳ trước' : <>{change! < 0 ? <ArrowDownOutlined /> : <ArrowUpOutlined />} {formatNumber(Math.abs(change!), 1)}% so với kỳ trước</>}
        </div>
      ) : hint ? <div className="metric-hint">{hint}</div> : null}
    </Card>
  )
}
