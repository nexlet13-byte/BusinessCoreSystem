import { render, screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { App } from '../src/App'
import { jsonResponse, sampleDashboard } from './fixtures'

/** 呼ばれた URL（クエリつき）の一覧。 */
function calledUrls(fetchMock: ReturnType<typeof vi.fn>): string[] {
  return fetchMock.mock.calls.map((call) => String(call[0]))
}

/** 読み込みが終わって合計のカードが出るまで待ち、売上のカードの金額を返す（同じ金額が順位表にも出るので、合計の欄の中だけを見る）。 */
async function findTotalAmount(): Promise<HTMLElement> {
  const total = await screen.findByRole('region', { name: '合計' })
  return within(total).getByText('1,500,000円')
}

describe('App', () => {
  const fetchMock = vi.fn<typeof fetch>()

  beforeEach(() => {
    fetchMock.mockReset()
    vi.stubGlobal('fetch', fetchMock)
  })
  afterEach(() => {
    vi.unstubAllGlobals()
  })

  it('読み込み中を表示してから、合計・順位表を表示する', async () => {
    fetchMock.mockResolvedValue(jsonResponse(sampleDashboard))

    render(<App />)

    expect(screen.getByRole('status')).toHaveTextContent('読み込み中')
    expect(await findTotalAmount()).toBeInTheDocument()
    expect(screen.getByText('C0002 さくら物産')).toBeInTheDocument()
    expect(screen.getByText('P-2002 コーヒーメーカー')).toBeInTheDocument()
    expect(screen.getByRole('status')).toBeEmptyDOMElement()
  })

  it('最初は直近 12 か月の期間で呼ぶ', async () => {
    fetchMock.mockResolvedValue(jsonResponse(sampleDashboard))

    render(<App />)
    await findTotalAmount()

    expect(calledUrls(fetchMock)[0]).toMatch(/^\/api\/sales-dashboard\?from=\d{4}-\d{2}-01&to=\d{4}-\d{2}-\d{2}$/)
  })

  it('権限がなければ、その旨を表示する（403）', async () => {
    fetchMock.mockResolvedValue(new Response(null, { status: 403 }))

    render(<App />)

    expect(await screen.findByRole('alert')).toHaveTextContent('権限がありません')
  })

  it('ログインが切れていれば、ログイン画面への案内を出す（401）', async () => {
    fetchMock.mockResolvedValue(new Response(null, { status: 401 }))

    render(<App />)

    expect(await screen.findByRole('link', { name: 'ログイン画面' })).toHaveAttribute('href', '/Account/Login')
  })

  it('通信に失敗したら、再読み込みで取り直せる', async () => {
    fetchMock.mockRejectedValueOnce(new TypeError('Failed to fetch')).mockResolvedValue(jsonResponse(sampleDashboard))

    render(<App />)
    await userEvent.click(await screen.findByRole('button', { name: '再読み込み' }))

    expect(await findTotalAmount()).toBeInTheDocument()
    expect(fetchMock).toHaveBeenCalledTimes(2)
  })

  it('同じ期間のまま「表示」を押しても、読み込み直す', async () => {
    fetchMock.mockResolvedValue(jsonResponse(sampleDashboard))
    render(<App />)
    await findTotalAmount()

    await userEvent.click(screen.getByRole('button', { name: '表示' }))

    await waitFor(() => {
      expect(fetchMock).toHaveBeenCalledTimes(2)
    })
    expect(calledUrls(fetchMock)[1]).toBe(calledUrls(fetchMock)[0])
  })

  it('期間を変えて「表示」を押すと、その期間で読み込み直す', async () => {
    fetchMock.mockResolvedValue(jsonResponse(sampleDashboard))
    render(<App />)
    await findTotalAmount()

    const from = screen.getByLabelText('売上日（開始）')
    await userEvent.clear(from)
    await userEvent.type(from, '2025-04-01')
    await userEvent.click(screen.getByRole('button', { name: '表示' }))

    await waitFor(() => {
      expect(calledUrls(fetchMock).at(-1)).toContain('from=2025-04-01')
    })
  })
})
