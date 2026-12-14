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
