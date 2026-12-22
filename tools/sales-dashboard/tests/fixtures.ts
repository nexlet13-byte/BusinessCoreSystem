import type { Dashboard } from '../src/api/types'

/** テストで使う、基幹の API の応答の例（手で計算できる数字）。 */
export const sampleDashboard: Dashboard = {
  from: '2026-01-01',
  to: '2026-03-31',
  total: { amount: 1_500_000, previousAmount: 1_200_000, percent: 125, count: 12 },
  months: [
    { month: '2026-01', amount: 500_000, previousAmount: 400_000, percent: 125, count: 4 },
    { month: '2026-02', amount: 0, previousAmount: 0, percent: null, count: 0 },
    { month: '2026-03', amount: 1_000_000, previousAmount: 800_000, percent: 125, count: 8 },
  ],
  topCustomers: [
    { label: 'C0002 さくら物産', amount: 900_000, share: 0.6 },
    { label: 'C0001 みなと食品', amount: 600_000, share: 0.4 },
  ],
  topProducts: [{ label: 'P-2002 コーヒーメーカー', amount: 1_500_000, share: 1 }],
}

/** `fetch` の応答（JSON）を作る。 */
export function jsonResponse(body: unknown, status = 200): Response {
  return new Response(JSON.stringify(body), { status, headers: { 'Content-Type': 'application/json' } })
}
