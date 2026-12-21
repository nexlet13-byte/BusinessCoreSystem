import { parseDashboard } from './parse'
import { ApiError, type Dashboard, type DateRange } from './types'

/** API の場所（基幹の画面と同じオリジンなので、Cookie がそのまま送られる）。 */
const ENDPOINT = '/api/sales-dashboard'

/** `fetchDashboard` の追加の指定。 */
export interface FetchOptions {
  /** 呼び出しを取り消す合図（期間を変えて、前の呼び出しが不要になったときなど）。 */
  readonly signal?: AbortSignal
  /** 通信の関数。テストで差し替える（省略時はブラウザの `fetch`）。 */
  readonly fetchImpl?: typeof fetch
}

/**
 * 400 の応答（ProblemDetails）から、理由の文を取り出す。読めなければ既定の文にする。
 *
 * @param response 400 の応答。
 */
async function readProblemDetail(response: Response): Promise<string> {
  try {
    const body: unknown = await response.json()
    if (typeof body === 'object' && body !== null && 'detail' in body && typeof body.detail === 'string') {
      return body.detail
    }
  } catch {
    // 本文が JSON でなければ、既定の文にする。
  }
  return '条件が正しくありません。'
}

/**
 * ダッシュボードの内容を、基幹の API から取得する。
 *
 * @param range 売上日の期間。
 * @param options 取り消しの合図や、通信の関数の差し替え。
 * @returns 型の付いたダッシュボード。
 * @throws {ApiError} 失敗したとき（種類は `ApiError.kind`）。取り消した場合は、`AbortError` をそのまま投げる。
 */
export async function fetchDashboard(range: DateRange, options: FetchOptions = {}): Promise<Dashboard> {
  const { signal, fetchImpl = fetch } = options
  const query = new URLSearchParams({ from: range.from, to: range.to })

  let response: Response
  try {
    response = await fetchImpl(`${ENDPOINT}?${query.toString()}`, {
      headers: { Accept: 'application/json' },
      credentials: 'same-origin',
      ...(signal ? { signal } : {}),
    })
  } catch (error) {
    if (error instanceof DOMException && error.name === 'AbortError') throw error
    throw new ApiError('network', 'サーバーに接続できません。')
  }

  if (response.status === 401) throw new ApiError('unauthorized', 'ログインしていません。')
  if (response.status === 403) throw new ApiError('forbidden', '売上を照会する権限がありません。')
  if (response.status === 400) throw new ApiError('badRequest', await readProblemDetail(response))
  if (!response.ok) throw new ApiError('server', `サーバーでエラーが起きました（${response.status}）。`)

  let json: unknown
  try {
    json = await response.json()
  } catch {
    throw new ApiError('invalidResponse', '応答を JSON として読めません。')
  }
  return parseDashboard(json)
}
