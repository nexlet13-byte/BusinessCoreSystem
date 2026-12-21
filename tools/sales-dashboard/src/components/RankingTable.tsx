import type { DashboardRank } from '../api/types'
import { formatShare, formatYen } from '../format'

/** `RankingTable` の引数。 */
interface RankingTableProps {
  /** 表の見出し（例「得意先別の上位」）。 */
  readonly title: string
  /** 売上の大きい順の行。 */
  readonly rows: readonly DashboardRank[]
}

/** 売上の順位表。構成比は、数字と横棒（棒の長さが構成比）で見せる。 */
export function RankingTable({ title, rows }: RankingTableProps) {
  return (
    <section aria-label={title}>
      <h2 className="dashboard-heading">{title}</h2>
      {rows.length === 0 ? (
        <p className="dashboard-empty">該当するデータがありません。</p>
      ) : (
        <table className="dashboard-table">
          <thead>
            <tr>
              <th scope="col">順位</th>
              <th scope="col">名称</th>
              <th scope="col">売上（税抜）</th>
              <th scope="col">構成比</th>
            </tr>
          </thead>
          <tbody>
            {rows.map((row, index) => (
              <tr key={row.label}>
                <td className="num">{index + 1}</td>
                <td>{row.label}</td>
                <td className="num">{formatYen(row.amount)}</td>
                <td className="share">
                  <span className="share-bar" style={{ width: `${Math.round(row.share * 100)}%` }} aria-hidden="true" />
                  <span className="share-text">{formatShare(row.share)}</span>
                </td>
              </tr>
            ))}
          </tbody>
        </table>
      )}
    </section>
  )
}
