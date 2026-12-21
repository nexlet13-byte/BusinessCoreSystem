// ダッシュボード（TypeScript）の静的解析。型情報を使う規則（typescript-eslint の recommendedTypeChecked）と React Hooks の規則。
import js from '@eslint/js'
import reactHooks from 'eslint-plugin-react-hooks'
import globals from 'globals'
import tseslint from 'typescript-eslint'

export default tseslint.config(
  { ignores: ['node_modules/', '../../src/BusinessCore.Web/wwwroot/dashboard/'] },
  js.configs.recommended,
  ...tseslint.configs.recommendedTypeChecked,
  reactHooks.configs.flat.recommended,
  {
    files: ['**/*.{ts,tsx}'],
    languageOptions: {
      globals: globals.browser,
      parserOptions: { projectService: true, tsconfigRootDir: import.meta.dirname },
    },
  },
  {
    // 設定ファイル（JavaScript）は、型情報なしで検査する。
    files: ['**/*.mjs'],
    ...tseslint.configs.disableTypeChecked,
  },
)
