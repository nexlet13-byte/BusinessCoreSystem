import { describe, expect, it } from 'vitest'
import { parseDashboard } from '../src/api/parse'
import { ApiError } from '../src/api/types'
import contract from './contract/sales-dashboard.json'
import { sampleDashboard } from './fixtures'

/** `parseDashboard` が投げる `ApiError` を取り出す。 */
function failure(json: unknown): ApiError {
  try {
    parseDashboard(json)
  } catch (error) {
    if (error instanceof ApiError) return error
    throw error
  }
  throw new Error('例外が投げられませんでした')
}

describe('parseDashboard', () => {
  it('正しい応答を型の付いた値にする', () => {
    expect(parseDashboard(structuredClone(sampleDashboard))).toEqual(sampleDashboard)
  })

  it('前年同期が null の応答も読める', () => {
    const json = { ...sampleDashboard, total: { ...sampleDashboard.total, previousAmount: null, percent: null } }
    expect(parseDashboard(json).total.percent).toBeNull()
  })

  it.each([[null], ['文字'], [42], [[]]])('オブジェクトでなければ誤り（%s）', (json) => {
    expect(failure(json).kind).toBe('invalidResponse')
  })

  it('項目が欠けていると、どの項目かを示して誤りにする', () => {
    const withoutCustomers = Object.fromEntries(Object.entries(sampleDashboard).filter(([key]) => key !== 'topCustomers'))
    expect(failure(withoutCustomers).message).toContain('topCustomers')
  })

  it('数値の項目が文字だと、配列の何番目かを示して誤りにする', () => {
    const json = { ...sampleDashboard, months: [{ month: '2026-01', amount: '500000', previousAmount: null, percent: null, count: 1 }] }
    expect(failure(json).message).toContain('months[0].amount')
  })

  it('null でよい項目が欠けているのも誤り（null と欠けは区別する）', () => {
    const json = { ...sampleDashboard, total: { amount: 1, percent: null, count: 1 } }
    expect(failure(json).message).toContain('total.previousAmount')
  })

  it('基幹の C# が返す JSON の見本（契約）を読める', () => {
    expect(parseDashboard(contract)).toEqual(sampleDashboard)
  })

  it.each([
    ['from', { from: '2026/01/01' }, 'from'],
    ['月', { months: [{ month: '2026-1', amount: 1, previousAmount: null, percent: null, count: 1 }] }, 'months[0].month'],
    ['伝票数が小数', { total: { amount: 1, previousAmount: null, percent: null, count: 1.5 } }, 'total.count'],
    ['構成比が 1 を超える', { topProducts: [{ label: 'P', amount: 1, share: 1.2 }] }, 'topProducts[0].share'],
    ['構成比がマイナス', { topProducts: [{ label: 'P', amount: 1, share: -0.1 }] }, 'topProducts[0].share'],
  ])('形や範囲が違えば誤り（%s）', (_name, override, path) => {
    expect(failure({ ...sampleDashboard, ...override }).message).toContain(path)
  })

  it('数値が有限でなければ誤り', () => {
    const json = { ...sampleDashboard, total: { ...sampleDashboard.total, amount: Number.POSITIVE_INFINITY } }
    expect(failure(json).kind).toBe('invalidResponse')
  })
})
