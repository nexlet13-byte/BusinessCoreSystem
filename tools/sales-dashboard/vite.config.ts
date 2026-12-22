import react from '@vitejs/plugin-react'
import { loadEnv } from 'vite'
import { defineConfig } from 'vitest/config'

/** ビルドの出力先。基幹の Web アプリが静的ファイルとして配る場所（コミットしない。.gitignore 済み）。 */
const OUT_DIR = '../../src/BusinessCore.Web/wwwroot/dashboard'

/** 開発サーバーが API とログイン画面を中継する先の既定（基幹を `dotnet run --launch-profile https` で起動したときの URL）。 */
const DEFAULT_BACKEND = 'https://localhost:7022'

// 中継先は、環境変数 BACKEND_URL（または .env）で変えられる。
export default defineConfig(({ mode }) => {
  const backend = loadEnv(mode, '.', '')['BACKEND_URL'] ?? DEFAULT_BACKEND
  return {
    plugins: [react()],
    // 基幹が `/dashboard/` で配るので、読み込む先の URL の頭をそれにそろえる（開発サーバーも http://localhost:5173/dashboard/ で開く）。
    base: '/dashboard/',
    build: {
      // グラフの部品（recharts）を含むので 500 kB を超える。基幹の画面の中の 1 ページで、社内で使うため、分割はしない。
      chunkSizeWarningLimit: 800,
      outDir: OUT_DIR,
      emptyOutDir: true,
      cssCodeSplit: false,
      rollupOptions: {
        // 基幹の画面（Razor）が固定の名前で読み込むので、ファイル名にハッシュを付けない。
        input: 'src/main.tsx',
        output: {
          entryFileNames: 'dashboard.js',
          chunkFileNames: 'dashboard-[name].js',
          assetFileNames: (asset: { names: string[] }) =>
            asset.names.some((name) => name.endsWith('.css')) ? 'dashboard.css' : 'assets/[name][extname]',
        },
      },
    },
    server: {
      proxy: {
        '/api': { target: backend, secure: false },
        '/Account': { target: backend, secure: false },
      },
    },
    test: {
      environment: 'jsdom',
      setupFiles: ['tests/setup.ts'],
      include: ['tests/**/*.test.{ts,tsx}'],
    },
  }
})
