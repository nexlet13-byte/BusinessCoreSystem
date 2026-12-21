import { describe, expect, it, vi } from 'vitest'
import { fetchDashboard } from '../src/api/client'
import { ApiError } from '../src/api/types'
import { jsonResponse, sampleDashboard } from './fixtures'

const range = { from: '2026-01-01', to: '2026-03-31' }

/** 失敗した呼び出しの `ApiError` を取り出す。 */
async function failureOf(fetchImpl: typeof fetch): Promise<ApiError> {
  try {
    await fetchDashboard(range, { fetchImpl })
  } catch (error) {
    if (error instanceof ApiError) return error
    throw error
  }
  throw new Error('例外が投げられませんでした')
}

describe('fetchDashboard', () => {
  it('期間をクエリに付けて呼び、応答を型にして返す', async () => {
    const fetchImpl = vi.fn<typeof fetch>().mockResolvedValue(jsonResponse(sampleDashboard))

    const result = await fetchDashboard(range, { fetchImpl })

    expect(result).toEqual(sampleDashboard)
    expect(fetchImpl).toHaveBeenCalledWith(
      '/api/sales-dashboard?from=2026-01-01&to=2026-03-31',
      expect.objectContaining({ credentials: 'same-origin' }),
    )
  })

  it.each([
    [401, 'unauthorized'],
    [403, 'forbidden'],
    [500, 'server'],
    [404, 'server'],
  ] as const)('ステータス %i は %s の失敗にする', async (status, kind) => {
    const error = await failureOf(vi.fn<typeof fetch>().mockResolvedValue(new Response(null, { status })))
    expect(error.kind).toBe(kind)
  })

  it('400 は、基幹が返した理由を使う', async () => {
    const response = jsonResponse({ title: '条件が正しくありません。', detail: '期間は5年以内にしてください。' }, 400)

    const error = await failureOf(vi.fn<typeof fetch>().mockResolvedValue(response))

    expect(error.kind).toBe('badRequest')
    expect(error.message).toBe('期間は5年以内にしてください。')
  })

  it('400 の本文が読めなければ既定の文にする', async () => {
    const error = await failureOf(vi.fn<typeof fetch>().mockResolvedValue(new Response('<html>', { status: 400 })))
    expect(error.message).toBe('条件が正しくありません。')
  })

  it('通信できなければ network の失敗にする', async () => {
    const error = await failureOf(vi.fn<typeof fetch>().mockRejectedValue(new TypeError('Failed to fetch')))
    expect(error.kind).toBe('network')
  })

  it('取り消したときは、失敗にせず AbortError をそのまま投げる', async () => {
    const abort = new DOMException('取り消し', 'AbortError')
    const fetchImpl = vi.fn<typeof fetch>().mockRejectedValue(abort)

    await expect(fetchDashboard(range, { fetchImpl })).rejects.toBe(abort)
  })

  it('JSON でない応答は invalidResponse', async () => {
    const error = await failureOf(vi.fn<typeof fetch>().mockResolvedValue(new Response('<html>ログイン</html>', { status: 200 })))
    expect(error.kind).toBe('invalidResponse')
  })

  it('形が違う JSON は invalidResponse', async () => {
    const error = await failureOf(vi.fn<typeof fetch>().mockResolvedValue(jsonResponse({ total: 1 })))
    expect(error.kind).toBe('invalidResponse')
  })
})
