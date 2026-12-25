// 画面の JavaScript の静的解析。抜けや間違いを見つけるためのもので、すべて警告にする。
import js from "@eslint/js";
import jsdoc from "eslint-plugin-jsdoc";
import globals from "globals";

const asWarnings = (rules) => Object.fromEntries(
  Object.entries(rules)
    .filter(([, value]) => value !== "off")
    .map(([name]) => [name, "warn"]));

export default [
  {
    // TypeScript にしたもの（tools/web-scripts でビルドした成果物）は、そちらの ESLint と tsc で検査する。TypeScript にした順に足す。
    ignores: [
      "src/BusinessCore.Web/wwwroot/js/closing.js",
      "src/BusinessCore.Web/wwwroot/js/customer-form.js",
      "src/BusinessCore.Web/wwwroot/js/journal-popup.js",
      "src/BusinessCore.Web/wwwroot/js/report-switch.js",
      "src/BusinessCore.Web/wwwroot/js/quantity-toggle.js",
      "src/BusinessCore.Web/wwwroot/js/postal-address.js",
      "src/BusinessCore.Web/wwwroot/js/money-input.js",
      "src/BusinessCore.Web/wwwroot/js/site.js",
      "src/BusinessCore.Web/wwwroot/js/enter-navigation.js",
      "src/BusinessCore.Web/wwwroot/js/entry-assist.js",
      "src/BusinessCore.Web/wwwroot/js/opening-balance-import.js",
      "src/BusinessCore.Web/wwwroot/js/receipt-form.js",
      "src/BusinessCore.Web/wwwroot/js/sales-slip-form.js"
    ]
  },
  {
    files: ["src/BusinessCore.Web/wwwroot/js/**/*.js"],
    languageOptions: {
      sourceType: "script",
      globals: { ...globals.browser, ...globals.jquery, bootstrap: "readonly" }
    },
    plugins: { jsdoc },
    settings: {
      jsdoc: { preferredTypes: {} }
    },
    rules: {
      ...asWarnings(js.configs.recommended.rules),
      ...jsdoc.configs["flat/recommended"].rules,
      // 型の名前の確認では、jQuery の型を定義済みとして扱う。
      "jsdoc/no-undefined-types": ["warn", { definedTypes: ["jQuery"] }]
    }
  }
];
