import { ApiError, type Dashboard, type DashboardMonth, type DashboardRank, type DashboardTotal } from './types'

/** 日付（`yyyy-MM-dd`）の形。 */
const DATE_PATTERN = /^\d{4}-\d{2}-\d{2}$/

/** 月（`yyyy-MM`）の形。 */
const MONTH_PATTERN = /^\d{4}-\d{2}$/

/** JSON の値が、キーと値の組（配列でも null でもないオブジェクト）か確かめる型ガード。 */
function isRecord(value: unknown): value is Record<string, unknown> {
  return typeof value === 'object' && value !== null && !Array.isArray(value)
}

/** 応答の形が想定と違うときの例外を作る。`path` は、どの項目かを示す（例 `months[2].amount`）。 */
function invalid(path: string, expected: string): ApiError {
  return new ApiError('invalidResponse', `応答の「${path}」が${expected}ではありません。`)
}

/** オブジェクトであることを確かめて返す。 */
function readRecord(value: unknown, path: string): Record<string, unknown> {
  if (!isRecord(value)) throw invalid(path, 'オブジェクト')
  return value
}

/** 有限の数値の項目を読む。 */
function readNumber(source: Record<string, unknown>, key: string, path: string): number {
  const value = source[key]
  if (typeof value !== 'number' || !Number.isFinite(value)) throw invalid(`${path}${key}`, '数値')
  return value
}

/** 数値か null の項目を読む（項目が欠けているのは null とは別で、誤りにする）。 */
function readNullableNumber(source: Record<string, unknown>, key: string, path: string): number | null {
  const value = source[key]
  if (value === null) return null
  return readNumber(source, key, path)
}

/** 整数の項目を読む（伝票数など）。 */
function readInteger(source: Record<string, unknown>, key: string, path: string): number {
  const value = readNumber(source, key, path)
  if (!Number.isInteger(value)) throw invalid(`${path}${key}`, '整数')
  return value
}

/** 0〜1 の範囲の数値の項目を読む（構成比）。 */
function readFraction(source: Record<string, unknown>, key: string, path: string): number {
  const value = readNumber(source, key, path)
  if (value < 0 || value > 1) throw invalid(`${path}${key}`, '0〜1 の数値')
  return value
}

/** 文字の項目を読む。 */
function readString(source: Record<string, unknown>, key: string, path: string): string {
  const value = source[key]
  if (typeof value !== 'string') throw invalid(`${path}${key}`, '文字')
  return value
}

/**
 * 決まった形（`pattern`）の文字の項目を読む（日付 `yyyy-MM-dd` や月 `yyyy-MM`）。
 *
 * @param expected 形の説明（エラー文に使う）。
 */
function readPattern(source: Record<string, unknown>, key: string, path: string, pattern: RegExp, expected: string): string {
  const value = readString(source, key, path)
  if (!pattern.test(value)) throw invalid(`${path}${key}`, expected)
  return value
}

/**
 * 配列の項目を読み、要素を 1 つずつ `parseItem` で型に変える。
 *
 * @typeParam T 要素の型。
 */
function readArray<T>(
  source: Record<string, unknown>,
  key: string,
  parseItem: (item: unknown, path: string) => T,
): T[] {
  const value = source[key]
  if (!Array.isArray(value)) throw invalid(key, '配列')
  return value.map((item: unknown, index) => parseItem(item, `${key}[${index}].`))
}

/** `total`（期間全体の合計）を読む。 */
function parseTotal(value: unknown, path: string): DashboardTotal {
  const source = readRecord(value, path)
  return {
    amount: readNumber(source, 'amount', path),
    previousAmount: readNullableNumber(source, 'previousAmount', path),
    percent: readNullableNumber(source, 'percent', path),
    count: readInteger(source, 'count', path),
  }
}

/** `months` の 1 要素（月ごとの売上）を読む。 */
function parseMonth(value: unknown, path: string): DashboardMonth {
  const source = readRecord(value, path)
  return {
    month: readPattern(source, 'month', path, MONTH_PATTERN, 'yyyy-MM の形'),
    amount: readNumber(source, 'amount', path),
    previousAmount: readNullableNumber(source, 'previousAmount', path),
    percent: readNullableNumber(source, 'percent', path),
    count: readInteger(source, 'count', path),
  }
}

/** `topCustomers`・`topProducts` の 1 要素（順位表の 1 行）を読む。 */
function parseRank(value: unknown, path: string): DashboardRank {
  const source = readRecord(value, path)
  return {
    label: readString(source, 'label', path),
    amount: readNumber(source, 'amount', path),
    share: readFraction(source, 'share', path),
  }
}

/**
 * API が返した JSON を、`Dashboard` 型に変える。
 *
 * `response.json()` の結果は何でもありうるので `unknown` として受け取り、型ガードで 1 項目ずつ確かめる
 * （`as Dashboard` で型を言い張ると、API の形が変わっても、画面の奥で初めて壊れる）。
 *
 * @param json `response.json()` の結果。
 * @returns 型の付いたダッシュボード。
 * @throws {ApiError} 形が想定と違うとき（`kind` は `invalidResponse`）。
 */
export function parseDashboard(json: unknown): Dashboard {
  const source = readRecord(json, '応答全体')
  return {
    from: readPattern(source, 'from', '', DATE_PATTERN, 'yyyy-MM-dd の形'),
    to: readPattern(source, 'to', '', DATE_PATTERN, 'yyyy-MM-dd の形'),
    total: parseTotal(source['total'], 'total.'),
    months: readArray(source, 'months', parseMonth),
    topCustomers: readArray(source, 'topCustomers', parseRank),
    topProducts: readArray(source, 'topProducts', parseRank),
  }
}
