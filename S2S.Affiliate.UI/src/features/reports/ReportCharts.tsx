import { Card, Empty } from 'antd'
import { Bar, BarChart, CartesianGrid, Cell, Pie, PieChart, ResponsiveContainer, Tooltip, XAxis, YAxis } from 'recharts'

import type { ReportMetricView } from '../../api/reportsApi'
import { currencyPrecision, formatCompact, formatNumber } from '../../shared/utils/format'
import { conversionDistribution } from './reportData'

const reportColors = ['#0f766e', '#e99b36', '#5378c7', '#9470c4', '#dc7189', '#4ba1b3', '#75964b', '#96a4b4']
const tooltipStyle = { borderRadius: 10, border: '1px solid #e3e9ef', fontSize: 12 }

export function RankingChart({ title, caption, rows, valueLabel, suffix, color = '#0f766e', extra }: {
  title: string
  caption: string
  rows: { name: string; value: number }[]
  valueLabel: string
  suffix?: string
  color?: string
  extra?: React.ReactNode
}) {
  const top = [...rows].sort((a, b) => b.value - a.value).slice(0, 8)
  const hasValues = top.some((row) => row.value !== 0)
  return (
    <Card title={title} extra={extra}>
      <p className="chart-caption">{caption}</p>
      {hasValues ? <div className="chart-container" role="img" aria-label={`${title}. ${top.map((row) => `${row.name}: ${formatNumber(row.value)} ${suffix ?? ''}`).join('; ')}`}>
        <ResponsiveContainer width="100%" height={Math.max(240, top.length * 40)}>
          <BarChart data={top} layout="vertical" margin={{ top: 4, right: 24, bottom: 0, left: 0 }} accessibilityLayer>
            <CartesianGrid stroke="#edf1f5" strokeDasharray="4 4" horizontal={false} />
            <XAxis type="number" tickFormatter={formatCompact} axisLine={false} tickLine={false} tick={{ fontSize: 11, fill: '#64748b' }} />
            <YAxis type="category" dataKey="name" width={110} axisLine={false} tickLine={false} tick={{ fontSize: 11, fill: '#536579' }} tickFormatter={(name: string) => name.length > 17 ? `${name.slice(0, 16)}…` : name} />
            <Tooltip cursor={{ fill: '#f3f6f8' }} contentStyle={tooltipStyle} formatter={(value) => [`${formatNumber(Number(value), currencyPrecision(suffix))}${suffix ? ` ${suffix}` : ''}`, valueLabel]} />
            <Bar dataKey="value" name={valueLabel} fill={color} radius={[0, 5, 5, 0]} maxBarSize={24} isAnimationActive={false} />
          </BarChart>
        </ResponsiveContainer>
      </div> : <Empty image={Empty.PRESENTED_IMAGE_SIMPLE} description="Chưa có số liệu để vẽ biểu đồ" />}
    </Card>
  )
}

// Biểu đồ phân bổ dùng tập dòng đã chọn để tỷ trọng khớp phạm vi báo cáo đang xem.
export function DistributionChart({ title, caption, rows, centerValue, centerLabel, suffix }: {
  title: string
  caption: string
  rows: { name: string; value: number }[]
  centerValue: string
  centerLabel: string
  suffix?: string
}) {
  const positive = rows.filter((row) => row.value > 0)
  return <Card title={title}>
    <p className="chart-caption">{caption}</p>
    {positive.length ? <>
      <div className="donut-wrap" role="img" aria-label={`${title}. ${rows.map((row) => `${row.name}: ${formatNumber(row.value)}`).join('; ')}`}>
        <ResponsiveContainer width="100%" height={240}>
          <PieChart accessibilityLayer>
            <Pie data={rows} dataKey="value" nameKey="name" innerRadius={76} outerRadius={100} paddingAngle={rows.filter((row) => row.value > 0).length > 1 ? 3 : 0} stroke="none" isAnimationActive={false}>
              {rows.map((row, index) => <Cell key={row.name} fill={reportColors[index % reportColors.length]} />)}
            </Pie>
            <Tooltip contentStyle={tooltipStyle} formatter={(value) => `${formatNumber(Number(value), currencyPrecision(suffix))}${suffix ? ` ${suffix}` : ''}`} />
          </PieChart>
        </ResponsiveContainer>
        <div className="donut-center"><strong>{centerValue}</strong><span>{centerLabel}</span></div>
      </div>
      <div className="chart-legend">{rows.map((row, index) => <div className="chart-legend-item" key={row.name}><span className="legend-dot" style={{ background: reportColors[index % reportColors.length] }} />{row.name}</div>)}</div>
    </> : <Empty image={Empty.PRESENTED_IMAGE_SIMPLE} description="Chưa có số liệu để vẽ biểu đồ" />}
  </Card>
}

export function MetricCharts({ metric }: { metric: ReportMetricView }) {
  return <div className="dashboard-chart-grid">
    <RankingChart title="Doanh thu & hoa hồng" caption="Các khoản được ghi nhận trong khoảng ngày đã chọn." rows={[{ name: 'Doanh thu', value: metric.revenue }, { name: 'Hoa hồng', value: metric.commission }]} valueLabel="Giá trị" />
    <DistributionChart title="Phân bố chuyển đổi" caption="Số chuyển đổi đánh dấu gian lận trong tổng chuyển đổi." rows={conversionDistribution(metric)} centerValue={formatCompact(metric.conversions)} centerLabel="Tổng chuyển đổi" />
  </div>
}
