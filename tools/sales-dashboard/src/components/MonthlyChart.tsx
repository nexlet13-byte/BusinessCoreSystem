import { Bar, CartesianGrid, ComposedChart, Legend, Line, ResponsiveContainer, Tooltip, XAxis, YAxis } from 'recharts'
import type { DashboardMonth } from '../api/types'
import { formatMonth, formatPercent, formatTenThousand, formatYen, isMonthEnd, isMonthStart, toTenThousand } from '../format'

/** グラフの 1 点（万円単位にした値）。 */
interface ChartPoint {
  readonly month: string
  readonly amount: number
  readonly previousAmount: number | null
}

/** `MonthlyChart` の引数。 */
interface MonthlyChartProps {
  /** 月ごとの売上。 */
  readonly months: readonly DashboardMonth[]
  /** 売上日の開始（`yyyy-MM-dd`）。月初でなければ、最初の月は途中からの売上なので、注意書きを出す。 */
  readonly from: string
  /** 売上日の終了（`yyyy-MM-dd`）。月末でなければ、最後の月は途中までの売上なので、注意書きを出す。 */
  readonly to: string
}

/** 月ごとの売上（棒）と前年同月（折れ線）のグラフと、同じ数字の表（「数字で見る」）。 */
export function MonthlyChart({ months, from, to }: MonthlyChartProps) {
  const points: ChartPoint[] = months.map((m) => ({
    month: m.month,
    amount: toTenThousand(m.amount),
    previousAmount: m.previousAmount === null ? null : toTenThousand(m.previousAmount),
  }))

  return (
    <section aria-label="月別の売上">
      <h2 className="h5 border-bottom pb-1 mb-2">月別の売上</h2>
      {/* グラフの図形は、読み上げでは意味が伝わらないので隠し、同じ数字の表（「数字で見る」）を読んでもらう。 */}
      <figure className="dashboard-chart">
        <figcaption className="visually-hidden">月別の売上（棒）と前年同月（折れ線）のグラフ。同じ数字は、下の「数字で見る」の表にあります。</figcaption>
        <div aria-hidden="true">
          <ResponsiveContainer width="100%" height={320}>
            <ComposedChart data={points} margin={{ top: 8, right: 16, bottom: 8, left: 8 }} accessibilityLayer={false}>
              <CartesianGrid strokeDasharray="3 3" />
              <XAxis dataKey="month" tickFormatter={(value: string) => value.slice(2)} />
              <YAxis unit="万" width={72} tickFormatter={(value: number) => formatTenThousand(value)} />
              <Tooltip
                formatter={(value) => (typeof value === 'number' ? `${formatTenThousand(value)}万円` : '')}
                labelFormatter={(label) => (typeof label === 'string' ? formatMonth(label) : '')}
              />
              <Legend />
              <Bar dataKey="amount" name="売上" fill="#0d6efd" isAnimationActive={false} />
              <Line dataKey="previousAmount" name="前年同月" stroke="#fd7e14" strokeWidth={2} dot={false} connectNulls isAnimationActive={false} />
            </ComposedChart>
          </ResponsiveContainer>
        </div>
      </figure>
      {!isMonthStart(from) && (
        <p className="text-muted small mb-1">最初の月（{formatMonth(from.slice(0, 7))}）は、{from} からの売上です（月の途中からなので、少なめに出ます）。</p>
      )}
      {!isMonthEnd(to) && (
        <p className="text-muted small mb-1">最後の月（{formatMonth(to.slice(0, 7))}）は、{to} までの売上です（月の途中なので、少なめに出ます）。</p>
      )}
      <details>
        <summary>数字で見る</summary>
        <table className="table table-sm table-hover align-middle small dashboard-table mt-2">
          <thead className="table-light text-nowrap">
            <tr>
              <th scope="col">月</th>
              <th scope="col">売上（税抜）</th>
              <th scope="col">前年同月</th>
              <th scope="col">前年比</th>
              <th scope="col">伝票数</th>
            </tr>
          </thead>
          <tbody>
            {months.map((m) => (
              <tr key={m.month}>
                <th scope="row">{formatMonth(m.month)}</th>
                <td className="text-end text-nowrap">{formatYen(m.amount)}</td>
                <td className="text-end text-nowrap">{m.previousAmount === null ? '－' : formatYen(m.previousAmount)}</td>
                <td className="text-end text-nowrap">{formatPercent(m.percent)}</td>
                <td className="text-end text-nowrap">{m.count}</td>
              </tr>
            ))}
          </tbody>
        </table>
      </details>
    </section>
  )
}
