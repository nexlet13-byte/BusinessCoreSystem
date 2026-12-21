import { useState } from 'react'
import type { ApiError, DateRange } from './api/types'
import { KpiCards } from './components/KpiCards'
import { MonthlyChart } from './components/MonthlyChart'
import { PeriodForm } from './components/PeriodForm'
import { RankingTable } from './components/RankingTable'
import { defaultRange } from './format'
import { useDashboard } from './hooks/useDashboard'
import './dashboard.css'

/** 失敗の内容を、利用者向けの文で表示する。失敗の種類（`kind`）ごとに、次にすることが違う。 */
function ErrorMessage({ error, onRetry }: { readonly error: ApiError; readonly onRetry: () => void }) {
  switch (error.kind) {
    case 'unauthorized':
      return (
        <p role="alert" className="dashboard-error">
          ログインの有効期限が切れました。<a href="/Account/Login">ログイン画面</a>から入り直してください。
        </p>
      )
    case 'forbidden':
      return (
        <p role="alert" className="dashboard-error">
          売上を照会する権限がありません。管理者に権限を依頼してください。
        </p>
      )
    case 'badRequest':
      return (
        <p role="alert" className="dashboard-error">
          {error.message}
        </p>
      )
    case 'invalidResponse':
      return (
        <p role="alert" className="dashboard-error">
          サーバーの応答が想定と違います（画面と API の版が合っていない可能性があります）。{error.message}
        </p>
      )
    case 'network':
    case 'server':
      return (
        <p role="alert" className="dashboard-error">
          {error.message}{' '}
          <button type="button" onClick={onRetry}>
            再読み込み
          </button>
        </p>
      )
  }
}

/** 売上ダッシュボード全体。期間を選ぶと、基幹の API から読み込み直して、合計・グラフ・順位表を表示する。 */
export function App() {
  const [range, setRange] = useState<DateRange>(() => defaultRange(new Date()))
  const { state, reload } = useDashboard(range)

  return (
    <div className="dashboard">
      <PeriodForm value={range} onSubmit={setRange} />
      {state.status === 'loading' && (
        <p role="status" className="dashboard-loading">
          読み込み中…
        </p>
      )}
      {state.status === 'error' && <ErrorMessage error={state.error} onRetry={reload} />}
      {state.status === 'success' && (
        <>
          <KpiCards total={state.data.total} />
          <MonthlyChart months={state.data.months} to={state.data.to} />
          <div className="dashboard-columns">
            <RankingTable title="得意先別の上位" rows={state.data.topCustomers} />
            <RankingTable title="商品別の上位" rows={state.data.topProducts} />
          </div>
        </>
      )}
    </div>
  )
}
