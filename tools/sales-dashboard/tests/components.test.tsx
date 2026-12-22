import { render, screen, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { describe, expect, it, vi } from 'vitest'
import { KpiCards } from '../src/components/KpiCards'
import { MonthlyChart } from '../src/components/MonthlyChart'
import { PeriodForm } from '../src/components/PeriodForm'
import { RankingTable } from '../src/components/RankingTable'
import { sampleDashboard } from './fixtures'

describe('KpiCards', () => {
  it('売上・前年同期・前年比・伝票数を表示する', () => {
    render(<KpiCards total={sampleDashboard.total} />)

    expect(screen.getByText('1,500,000円')).toBeInTheDocument()
    expect(screen.getByText('1,200,000円')).toBeInTheDocument()
    expect(screen.getByText('125.0%')).toBeInTheDocument()
    expect(screen.getByText('12件')).toBeInTheDocument()
  })

  it('前年比が比べられないときは「－」を表示する', () => {
    render(<KpiCards total={{ amount: 100, previousAmount: null, percent: null, count: 1 }} />)

    expect(screen.getAllByText('－')).toHaveLength(2) // 前年同期と前年比
  })
})

describe('RankingTable', () => {
  it('順位・名称・売上・構成比を表示する', () => {
    render(<RankingTable title="得意先別の上位" rows={sampleDashboard.topCustomers} />)

    const rows = screen.getAllByRole('row')
    expect(rows).toHaveLength(3) // 見出し + 2 行
    expect(within(rows[1]!).getByText('C0002 さくら物産')).toBeInTheDocument()
    expect(within(rows[1]!).getByText('900,000円')).toBeInTheDocument()
    expect(within(rows[1]!).getByText('60.0%')).toBeInTheDocument()
  })

  it('行がなければ、その旨を表示する', () => {
    render(<RankingTable title="商品別の上位" rows={[]} />)

    expect(screen.getByText('該当するデータがありません。')).toBeInTheDocument()
    expect(screen.queryByRole('table')).not.toBeInTheDocument()
  })
})

describe('MonthlyChart', () => {
  it('グラフの説明と、同じ数字の表を出す（売上のない月は 0 円）', () => {
    render(<MonthlyChart months={sampleDashboard.months} from="2026-01-01" to="2026-03-31" />)

    expect(screen.getByRole('figure')).toHaveTextContent('月別の売上（棒）と前年同月（折れ線）のグラフ')
    const february = screen.getByRole('row', { name: /2026年2月/ })
    expect(within(february).getAllByText('0円')).toHaveLength(2) // 売上と前年同月
    // 前年同月が 0 の月は、前年比を比べられない（－）。
    expect(within(february).getByText('－')).toBeInTheDocument()
    expect(within(screen.getByRole('row', { name: /2026年3月/ })).getByText('125.0%')).toBeInTheDocument()
  })
})

describe('MonthlyChart の注意書き', () => {
  it('期間の終わりが月の途中なら、最後の月が途中までだと知らせる', () => {
    render(<MonthlyChart months={sampleDashboard.months} from="2026-01-01" to="2026-03-15" />)

    expect(screen.getByText(/2026年3月.*2026-03-15 までの売上/)).toBeInTheDocument()
  })

  it('期間の始まりが月の途中なら、最初の月が途中からだと知らせる', () => {
    render(<MonthlyChart months={sampleDashboard.months} from="2026-01-20" to="2026-03-31" />)

    expect(screen.getByText(/2026年1月.*2026-01-20 からの売上/)).toBeInTheDocument()
  })

  it('月末なら注意書きは出さない', () => {
    render(<MonthlyChart months={sampleDashboard.months} from="2026-01-01" to="2026-03-31" />)

    expect(screen.queryByText(/までの売上です/)).not.toBeInTheDocument()
    expect(screen.queryByText(/からの売上です/)).not.toBeInTheDocument()
  })
})

describe('PeriodForm', () => {
  it('日付が空なら、送らずに入力を促し、入力欄にエラーの印を付ける', async () => {
    const onSubmit = vi.fn()
    render(<PeriodForm value={{ from: '2026-01-01', to: '2026-03-31' }} onSubmit={onSubmit} />)

    await userEvent.clear(screen.getByLabelText('売上日（終了）'))
    await userEvent.click(screen.getByRole('button', { name: '表示' }))

    expect(onSubmit).not.toHaveBeenCalled()
    expect(screen.getByRole('alert')).toHaveTextContent('入力してください')
    expect(screen.getByLabelText('売上日（終了）')).toBeInvalid()
    expect(screen.getByLabelText('売上日（終了）')).toHaveAccessibleDescription(/入力してください/)
  })

  it('期間が正しければ onSubmit に渡す', async () => {
    const onSubmit = vi.fn()
    render(<PeriodForm value={{ from: '2026-01-01', to: '2026-03-31' }} onSubmit={onSubmit} />)

    await userEvent.click(screen.getByRole('button', { name: '表示' }))

    expect(onSubmit).toHaveBeenCalledWith({ from: '2026-01-01', to: '2026-03-31' })
  })

  it('開始が終了より後なら、送らずにメッセージを出す', async () => {
    const onSubmit = vi.fn()
    render(<PeriodForm value={{ from: '2026-01-01', to: '2026-03-31' }} onSubmit={onSubmit} />)

    const from = screen.getByLabelText('売上日（開始）')
    await userEvent.clear(from)
    await userEvent.type(from, '2026-04-01')
    await userEvent.click(screen.getByRole('button', { name: '表示' }))

    expect(onSubmit).not.toHaveBeenCalled()
    expect(screen.getByRole('alert')).toHaveTextContent('終了以前')
  })
})
