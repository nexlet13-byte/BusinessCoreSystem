import { describe, expect, it } from 'vitest'
import { defaultRange, formatMonth, formatPercent, formatShare, formatTenThousand, formatYen, isMonthEnd, isMonthStart, isValidRange, toIsoDate, toTenThousand } from '../src/format'

describe('formatYen', () => {
  it('3 桁ごとに区切って円を付ける', () => {
    expect(formatYen(1234567)).toBe('1,234,567円')
  })
  it('マイナスは符号を付ける', () => {
    expect(formatYen(-19800)).toBe('-19,800円')
  })
})

describe('formatPercent', () => {
  it.each([
    [123.4, '123.4%'],
    [50.1, '50.1%'],
    [100, '100.0%'],
    [-12.5, '-12.5%'],
    [1234.5, '1,234.5%'],
  ])('%s は %s', (percent, expected) => {
    expect(formatPercent(percent)).toBe(expected)
  })
  it('比べられないとき（null）は「－」', () => {
    expect(formatPercent(null)).toBe('－')
  })
})

describe('万円の表示', () => {
  it.each([
    [1_234_567, 123.5],
    [1_500, 0.2],
    [-1_500, -0.2],
    [0, 0],
  ])('toTenThousand(%s) は %s（マイナスもプラスと同じ向きで丸める）', (amount, expected) => {
    expect(toTenThousand(amount)).toBe(expected)
  })
  it('formatTenThousand は 3 桁ごとに区切る', () => {
    expect(formatTenThousand(12_345.6)).toBe('12,345.6')
  })
})

describe('formatShare', () => {
  it('構成比を小数 1 桁のパーセントにする', () => {
    expect(formatShare(0.46412)).toBe('46.4%')
  })
})

describe('formatMonth', () => {
  it('yyyy-MM を「2026年12月」にする', () => {
    expect(formatMonth('2026-12')).toBe('2026年12月')
    expect(formatMonth('2026-01')).toBe('2026年1月')
  })
  it('形が違えばそのまま返す', () => {
    expect(formatMonth('abc')).toBe('abc')
  })
})

describe('日付', () => {
  it('toIsoDate は地域の日付を yyyy-MM-dd にする（月・日は 0 埋め）', () => {
    expect(toIsoDate(new Date(2026, 0, 5, 0, 30))).toBe('2026-01-05')
  })
  it('defaultRange は 11 か月前の月初から今日まで', () => {
    expect(defaultRange(new Date(2026, 11, 21))).toEqual({ from: '2026-01-01', to: '2026-12-21' })
    expect(defaultRange(new Date(2026, 0, 15))).toEqual({ from: '2025-02-01', to: '2026-01-15' })
  })
  it.each([
    ['2026-03-01', true],
    ['2026-03-02', false],
    ['abc', false],
  ])('isMonthStart(%s) は %s', (date, expected) => {
    expect(isMonthStart(date)).toBe(expected)
  })
  it.each([
    ['2026-03-31', true],
    ['2026-02-28', true],
    ['2028-02-29', true],
    ['2028-02-28', false],
    ['2026-03-15', false],
    ['abc', false],
  ])('isMonthEnd(%s) は %s', (date, expected) => {
    expect(isMonthEnd(date)).toBe(expected)
  })
  it('isValidRange は開始が終了以前で、空でないときだけ true', () => {
    expect(isValidRange({ from: '2026-01-01', to: '2026-01-01' })).toBe(true)
    expect(isValidRange({ from: '2026-02-01', to: '2026-01-01' })).toBe(false)
    expect(isValidRange({ from: '', to: '2026-01-01' })).toBe(false)
  })
})
