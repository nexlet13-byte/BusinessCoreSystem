import { useCallback, useEffect, useState } from 'react'
import { fetchDashboard } from '../api/client'
import { ApiError, type DateRange, type LoadState } from '../api/types'

/** `useDashboard` の戻り値。 */
export interface UseDashboardResult {
  /** いまの読み込みの状態。 */
  readonly state: LoadState
  /** 同じ期間でもう一度読み込む（通信の失敗のあとなどに使う）。 */
  readonly reload: () => void
}

/** 終わった読み込みの結果。どの呼び出し（`key`）の結果かを覚えておく。 */
interface Settled {
  readonly key: string
  readonly state: LoadState
}

/**
 * 指定した期間のダッシュボードを読み込む（カスタムフック）。
 *
 * 期間が変わるたびに読み込み直す。前の読み込みがまだ終わっていなければ取り消すので、
 * 遅れて届いた古い結果が、新しい結果を上書きしない。
 * 「読み込み中」は state に持たず、「いまの呼び出しの結果がまだない」ことから求める
 * （effect の中で同期的に setState すると、余計な再描画が起きるため）。
 *
 * @param range 売上日の期間。
 * @returns 読み込みの状態と、再読み込みの関数。
 */
export function useDashboard(range: DateRange): UseDashboardResult {
  const [settled, setSettled] = useState<Settled | null>(null)
  // 再読み込みのたびに値が変わる番号。呼び出しの識別（key）に入れて、読み込みをやり直す。
  const [attempt, setAttempt] = useState(0)
  const { from, to } = range
  const key = `${from}|${to}|${attempt}`

  useEffect(() => {
    const controller = new AbortController()
    fetchDashboard({ from, to }, { signal: controller.signal }).then(
      (data) => {
        if (!controller.signal.aborted) setSettled({ key, state: { status: 'success', data } })
      },
      (error: unknown) => {
        if (controller.signal.aborted) return
        const apiError = error instanceof ApiError ? error : new ApiError('network', '予期しないエラーが起きました。')
        setSettled({ key, state: { status: 'error', error: apiError } })
      },
    )
    // 期間が変わったとき、画面を閉じたときに、読み込み中の通信を取り消す。
    return () => {
      controller.abort()
    }
  }, [from, to, key])

  const reload = useCallback(() => {
    setAttempt((current) => current + 1)
  }, [])

  const state: LoadState = settled?.key === key ? settled.state : { status: 'loading' }
  return { state, reload }
}
