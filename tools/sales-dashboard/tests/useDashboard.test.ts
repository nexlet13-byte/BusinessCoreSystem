import { act, renderHook, waitFor } from '@testing-library/react'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { useDashboard } from '../src/hooks/useDashboard'
import { jsonResponse, sampleDashboard } from './fixtures'

/** 呼び出し側から、いつ・どの応答を返すかを決められる `fetch` の応答。 */
function deferred(): { readonly promise: Promise<Response>; readonly resolve: (response: Response) => void } {
  let resolve: (response: Response) => void = () => undefined
  const promise = new Promise<Response>((r) => {
    resolve = r
  })
  return { promise, resolve }
}

describe('useDashboard', () => {
  const fetchMock = vi.fn<typeof fetch>()

  beforeEach(() => {
    fetchMock.mockReset()
    vi.stubGlobal('fetch', fetchMock)
  })
  afterEach(() => {
    vi.unstubAllGlobals()
  })

  it('読み込み中から成功に変わる', async () => {
    fetchMock.mockResolvedValue(jsonResponse(sampleDashboard))

    const { result } = renderHook(() => useDashboard({ from: '2026-01-01', to: '2026-03-31' }))

    expect(result.current.state.status).toBe('loading')
    await waitFor(() => {
      expect(result.current.state.status).toBe('success')
    })
  })

  it('期間を変えたあとに、前の期間の応答が遅れて届いても、新しい結果を上書きしない', async () => {
    const first = deferred()
    const second = deferred()
    fetchMock.mockReturnValueOnce(first.promise).mockReturnValueOnce(second.promise)

    const { result, rerender } = renderHook(({ from }) => useDashboard({ from, to: '2026-03-31' }), {
      initialProps: { from: '2026-01-01' },
    })
    rerender({ from: '2026-02-01' })
    // 新しい期間（2 回目）の応答が先に届き、そのあとで古い期間（1 回目）の応答が届く。
    await act(async () => {
      second.resolve(jsonResponse({ ...sampleDashboard, from: '2026-02-01' }))
      await second.promise
    })
    await act(async () => {
      first.resolve(jsonResponse({ ...sampleDashboard, from: '2026-01-01' }))
      await first.promise
    })

    const state = result.current.state
    expect(state.status).toBe('success')
    expect(state.status === 'success' ? state.data.from : '').toBe('2026-02-01')
  })

  it('取り消した通信の AbortSignal が、期間の変更で中止になる', () => {
    const signals: AbortSignal[] = []
    fetchMock.mockImplementation((_input, init) => {
      if (init?.signal) signals.push(init.signal)
      return new Promise<Response>(() => undefined)
    })

    const { rerender, unmount } = renderHook(({ from }) => useDashboard({ from, to: '2026-03-31' }), {
      initialProps: { from: '2026-01-01' },
    })
    rerender({ from: '2026-02-01' })
    expect(signals[0]?.aborted).toBe(true)
    expect(signals[1]?.aborted).toBe(false)

    unmount()
    expect(signals[1]?.aborted).toBe(true)
  })

  it('reload で同じ期間をもう一度読み込む', async () => {
    fetchMock.mockResolvedValue(jsonResponse(sampleDashboard))
    const { result } = renderHook(() => useDashboard({ from: '2026-01-01', to: '2026-03-31' }))
    await waitFor(() => {
      expect(result.current.state.status).toBe('success')
    })

    act(() => {
      result.current.reload()
    })

    await waitFor(() => {
      expect(fetchMock).toHaveBeenCalledTimes(2)
    })
  })
})
