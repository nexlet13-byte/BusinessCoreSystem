import { describe, expect, it } from 'vitest'
import { defaultRange, formatMonth, formatRatio, formatShare, formatYen, isMonthEnd, isValidRange, toIsoDate } from '../src/format'

describe('formatYen', () => {
  it('3 桁ごとに区切って円を付ける', () => {
    expect(formatYen(1234567)).toBe('1,234,567円')
  })
  it('マイナスは符号を付ける', () => {
    expect(formatYen(-19800)).toBe('-19,800円')
  })
})

describe('formatRatio', () => {
  it.each([
    [1.2342, '123.4%'],
    [0.62653, '62.7%'],
    [1, '100.0%'],
  ])('%s は %s', (ratio, expected) => {
    expect(formatRatio(ratio)).toBe(expected)
  })
  it('比べられないとき（null）は「－」', () => {
    expect(formatRatio(null)).toBe('－')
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
