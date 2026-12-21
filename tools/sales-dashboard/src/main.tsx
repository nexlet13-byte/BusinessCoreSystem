import { StrictMode } from 'react'
import { createRoot } from 'react-dom/client'
import { App } from './App'

/** 基幹の画面（Views/Dashboard/Index.cshtml）と、開発用の index.html にある、ダッシュボードの入れ物。 */
const container = document.getElementById('dashboard-root')
if (container === null) {
  throw new Error('入れ物（#dashboard-root）が見つかりません。')
}

createRoot(container).render(
  <StrictMode>
    <App />
  </StrictMode>,
)
