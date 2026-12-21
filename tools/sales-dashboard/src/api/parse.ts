import { ApiError, type Dashboard, type DashboardMonth, type DashboardRank, type DashboardTotal } from './types'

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

/** 数値か null の項目を読む（欠けている項目も null と同じではなく、誤りにする）。 */
function readNullableNumber(source: Record<string, unknown>, key: string, path: string): number | null {
  const value = source[key]
  if (value === null) return null
  return readNumber(source, key, path)
}

/** 文字の項目を読む。 */
function readString(source: Record<string, unknown>, key: string, path: string): string {
  const value = source[key]
  if (typeof value !== 'string') throw invalid(`${path}${key}`, '文字')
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

function parseTotal(value: unknown, path: string): DashboardTotal {
  const source = readRecord(value, path)
  return {
    amount: readNumber(source, 'amount', path),
    previousAmount: readNullableNumber(source, 'previousAmount', path),
    ratio: readNullableNumber(source, 'ratio', path),
    count: readNumber(source, 'count', path),
  }
}

function parseMonth(value: unknown, path: string): DashboardMonth {
  const source = readRecord(value, path)
  return {
    month: readString(source, 'month', path),
    amount: readNumber(source, 'amount', path),
    previousAmount: readNullableNumber(source, 'previousAmount', path),
    count: readNumber(source, 'count', path),
  }
}

function parseRank(value: unknown, path: string): DashboardRank {
  const source = readRecord(value, path)
  return {
    label: readString(source, 'label', path),
    amount: readNumber(source, 'amount', path),
    share: readNumber(source, 'share', path),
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
    from: readString(source, 'from', ''),
    to: readString(source, 'to', ''),
    total: parseTotal(source['total'], 'total.'),
    months: readArray(source, 'months', parseMonth),
    topCustomers: readArray(source, 'topCustomers', parseRank),
    topProducts: readArray(source, 'topProducts', parseRank),
  }
}
