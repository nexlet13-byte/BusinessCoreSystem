/**
 * 基幹の JSON API（`GET /api/sales-dashboard`）の型。
 *
 * 基幹側の `SalesDashboardModel`（C#）と同じ形にしてある。変えるときは、C# の `SalesDashboardModel`、
 * このファイル、`parse.ts` の 3 か所を直す。
 */

/** 期間全体の合計。 */
export interface DashboardTotal {
  /** 売上（税抜、円）。 */
  readonly amount: number
  /** 前年同期の売上（税抜、円）。 */
  readonly previousAmount: number | null
  /** 前年比（%。基幹が小数第 1 位に丸めた値で、画面は丸め直さない。例 `187.5`）。前年同期が 0 以下なら null。 */
  readonly percent: number | null
  /** 伝票数（赤伝は引く）。 */
  readonly count: number
}

/** 月ごとの売上。 */
export interface DashboardMonth {
  /** 月（`yyyy-MM`）。 */
  readonly month: string
  /** 売上（税抜、円）。 */
  readonly amount: number
  /** 前年同月の売上（税抜、円）。 */
  readonly previousAmount: number | null
  /** 前年同月比（%。基幹が小数第 1 位に丸めた値）。前年同月が 0 以下なら null。 */
  readonly percent: number | null
  /** 伝票数（赤伝は引く）。 */
  readonly count: number
}

/** 順位表の 1 行（得意先別・商品別）。 */
export interface DashboardRank {
  /** 「コード 名称」の表示。 */
  readonly label: string
  /** 売上（税抜、円）。 */
  readonly amount: number
  /** 構成比（0〜1。売上がプラスの行の合計に対する割合）。 */
  readonly share: number
}

/** ダッシュボードの内容。 */
export interface Dashboard {
  /** 売上日の開始（`yyyy-MM-dd`）。 */
  readonly from: string
  /** 売上日の終了（`yyyy-MM-dd`）。 */
  readonly to: string
  readonly total: DashboardTotal
  /** 売上のない月も 0 で入っている。 */
  readonly months: readonly DashboardMonth[]
  readonly topCustomers: readonly DashboardRank[]
  readonly topProducts: readonly DashboardRank[]
}

/** 売上日の期間（`yyyy-MM-dd`）。 */
export interface DateRange {
  readonly from: string
  readonly to: string
}

/**
 * API 呼び出しの失敗の種類。
 *
 * - `unauthorized`: ログインしていない（401）
 * - `forbidden`: 権限がない（403）
 * - `badRequest`: 期間などの条件が正しくない（400）
 * - `server`: サーバーの失敗（上記以外のステータス）
 * - `network`: サーバーに届かなかった
 * - `invalidResponse`: 応答の形が想定と違う
 */
export type ApiErrorKind = 'unauthorized' | 'forbidden' | 'badRequest' | 'server' | 'network' | 'invalidResponse'

/** API 呼び出しの失敗。画面は `kind` を見て、利用者向けの文言を決める。 */
export class ApiError extends Error {
  /**
   * @param kind 失敗の種類。
   * @param message 理由（400 のときは、基幹が返した理由）。
   */
  constructor(
    readonly kind: ApiErrorKind,
    message: string,
  ) {
    super(message)
    this.name = 'ApiError'
  }
}

/**
 * 読み込みの状態。`status` の値で、持っている情報が決まる（判別可能なユニオン型）。
 * `switch (state.status)` で分けると、その枝の中では `data` や `error` を安全に使える。
 */
export type LoadState =
  | { readonly status: 'loading' }
  | { readonly status: 'success'; readonly data: Dashboard }
  | { readonly status: 'error'; readonly error: ApiError }
