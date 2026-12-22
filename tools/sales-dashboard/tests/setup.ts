import '@testing-library/jest-dom/vitest'
import { cleanup } from '@testing-library/react'
import { afterEach } from 'vitest'

// 画面の部品を、テストごとに片付ける（vitest の globals を使わないので、自分で登録する）。
afterEach(() => {
  cleanup()
})

// グラフ（recharts）が使う ResizeObserver は jsdom にない。何もしない代わりを置く。
globalThis.ResizeObserver = class {
  observe(): void {}
  unobserve(): void {}
  disconnect(): void {}
}
