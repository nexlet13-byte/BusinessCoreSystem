// 画面のスクリプト（TypeScript）の静的解析。型情報を使う規則（typescript-eslint の recommendedTypeChecked）。
import js from '@eslint/js'
import globals from 'globals'
import tseslint from 'typescript-eslint'

export default tseslint.config(
  { ignores: ['node_modules/'] },
  js.configs.recommended,
  ...tseslint.configs.recommendedTypeChecked,
  {
    files: ['**/*.ts'],
    languageOptions: {
      globals: { ...globals.browser, $: 'readonly', jQuery: 'readonly' },
      parserOptions: { projectService: true, tsconfigRootDir: import.meta.dirname },
    },
  },
  {
    // 設定ファイル（JavaScript）は、型情報なしで検査する。
    files: ['**/*.mjs'],
    ...tseslint.configs.disableTypeChecked,
  },
)
