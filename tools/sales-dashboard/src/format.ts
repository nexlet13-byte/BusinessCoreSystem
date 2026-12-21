import type { DateRange } from './api/types'

const yenFormat = new Intl.NumberFormat('ja-JP', { maximumFractionDigits: 0 })

/** 金額を「1,234円」の形にする（マイナスは「-1,234円」）。 */
export function formatYen(amount: number): string {
  return `${yenFormat.format(amount)}円`
}

/**
 * 前年比（1.0 が 100%）を、小数 1 桁のパーセントにする。比べられないとき（null）は「－」。
 * 基幹の売上集計の画面（`SalesSummaryComparison.RatioText`）と同じ表し方。
 */
export function formatRatio(ratio: number | null): string {
  return ratio === null ? '－' : `${(Math.round(ratio * 1000) / 10).toFixed(1)}%`
}

/** 構成比（0〜1）を、小数 1 桁のパーセントにする。 */
export function formatShare(share: number): string {
  return `${(Math.round(share * 1000) / 10).toFixed(1)}%`
}

/** `yyyy-MM` を「2026年12月」の形にする。形が違えばそのまま返す。 */
export function formatMonth(month: string): string {
  const match = /^(\d{4})-(\d{2})$/.exec(month)
  return match ? `${match[1]}年${Number(match[2])}月` : month
}

/** 日付を、ブラウザの地域の時刻で `yyyy-MM-dd` にする（`toISOString` は UTC になり、日本時間の朝だと前日にずれるので使わない）。 */
export function toIsoDate(date: Date): string {
  const month = String(date.getMonth() + 1).padStart(2, '0')
  const day = String(date.getDate()).padStart(2, '0')
  return `${date.getFullYear()}-${month}-${day}`
}

/** 既定の期間。11 か月前の月初から今日まで（今の月を含めて 12 か月）。 */
export function defaultRange(today: Date): DateRange {
  return { from: toIsoDate(new Date(today.getFullYear(), today.getMonth() - 11, 1)), to: toIsoDate(today) }
}

/** `yyyy-MM-dd` の日付が、その月の最後の日か。形が違えば false。 */
export function isMonthEnd(isoDate: string): boolean {
  const match = /^(\d{4})-(\d{2})-(\d{2})$/.exec(isoDate)
  if (!match) return false
  const [year, month, day] = [Number(match[1]), Number(match[2]), Number(match[3])]
  // 翌月の 0 日目は、その月の最後の日。
  return new Date(year, month, 0).getDate() === day
}

/** 期間が入力済みで、開始が終了以前か。`yyyy-MM-dd` は文字の順番が日付の順番と同じなので、文字のまま比べられる。 */
export function isValidRange(range: DateRange): boolean {
  return range.from !== '' && range.to !== '' && range.from <= range.to
}
