import type { DashboardTotal } from '../api/types'
import { formatPercent, formatYen } from '../format'

/** 数字 1 つぶんのカード。 */
function Card({ title, value, note }: { readonly title: string; readonly value: string; readonly note?: string }) {
  return (
    <div className="dashboard-card">
      <div className="dashboard-card-title">{title}</div>
      <div className="dashboard-card-value">{value}</div>
      {note !== undefined && <div className="dashboard-card-note">{note}</div>}
    </div>
  )
}

/** 合計（売上、前年同期、前年比、伝票数）を、カードで並べる。 */
export function KpiCards({ total }: { readonly total: DashboardTotal }) {
  return (
    <section aria-label="合計" className="dashboard-cards">
      <Card title="売上（税抜）" value={formatYen(total.amount)} />
      <Card title="前年同期" value={total.previousAmount === null ? '－' : formatYen(total.previousAmount)} />
      <Card title="前年比" value={formatPercent(total.percent)} note="前年同期がマイナスか 0 のときは比べられません" />
      <Card title="伝票数" value={`${total.count.toLocaleString('ja-JP')}件`} note="赤伝は引いた数" />
    </section>
  )
}
