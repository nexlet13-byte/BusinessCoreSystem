import { Bar, CartesianGrid, ComposedChart, Legend, Line, ResponsiveContainer, Tooltip, XAxis, YAxis } from 'recharts'
import type { DashboardMonth } from '../api/types'
import { formatMonth, formatRatio, formatYen, isMonthEnd } from '../format'

/** グラフの 1 点（万円単位にした値）。 */
interface ChartPoint {
  readonly month: string
  readonly amount: number
  readonly previousAmount: number | null
}

/** 円を万円にする（グラフの軸を読みやすくする）。 */
function toTenThousand(amount: number): number {
  return Math.round(amount / 1000) / 10
}

/** `MonthlyChart` の引数。 */
interface MonthlyChartProps {
  /** 月ごとの売上。 */
  readonly months: readonly DashboardMonth[]
  /** 売上日の終了（`yyyy-MM-dd`）。月末でなければ、最後の月は途中までの売上なので、注意書きを出す。 */
  readonly to: string
}

/** 月ごとの売上（棒）と前年同月（折れ線）のグラフと、同じ数字の表（「数字で見る」）。 */
export function MonthlyChart({ months, to }: MonthlyChartProps) {
  const points: ChartPoint[] = months.map((m) => ({
    month: m.month,
    amount: toTenThousand(m.amount),
    previousAmount: m.previousAmount === null ? null : toTenThousand(m.previousAmount),
  }))

  return (
    <section aria-label="月別の売上">
      <h2 className="dashboard-heading">月別の売上</h2>
      <div className="dashboard-chart" role="img" aria-label="月別の売上（棒）と前年同月（折れ線）のグラフ。数字は下の表にあります。">
        <ResponsiveContainer width="100%" height={320}>
          <ComposedChart data={points} margin={{ top: 8, right: 16, bottom: 8, left: 8 }}>
            <CartesianGrid strokeDasharray="3 3" />
            <XAxis dataKey="month" tickFormatter={(value: string) => value.slice(2)} />
            <YAxis unit="万" width={64} />
            <Tooltip formatter={(value) => `${String(value)}万円`} labelFormatter={(label) => (typeof label === 'string' ? formatMonth(label) : '')} />
            <Legend />
            <Bar dataKey="amount" name="売上" fill="#2f6fba" isAnimationActive={false} />
            <Line dataKey="previousAmount" name="前年同月" stroke="#d9822b" strokeWidth={2} dot={false} connectNulls isAnimationActive={false} />
          </ComposedChart>
        </ResponsiveContainer>
      </div>
      {!isMonthEnd(to) && (
        <p className="dashboard-note">最後の月（{formatMonth(to.slice(0, 7))}）は、{to} までの売上です（月の途中なので、少なめに出ます）。</p>
      )}
      <details>
        <summary>数字で見る</summary>
        <table className="dashboard-table">
          <thead>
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
                <td className="num">{formatYen(m.amount)}</td>
                <td className="num">{m.previousAmount === null ? '－' : formatYen(m.previousAmount)}</td>
                <td className="num">{formatRatio(m.previousAmount !== null && m.previousAmount > 0 ? m.amount / m.previousAmount : null)}</td>
                <td className="num">{m.count}</td>
              </tr>
            ))}
          </tbody>
        </table>
      </details>
    </section>
  )
}
