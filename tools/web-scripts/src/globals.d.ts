// 画面のスクリプトどうしで共有する、ブラウザーの大域（window）の型。
// 各スクリプトは classic script（import / export のないファイル）として出力されるので、ここの宣言が全ファイルに効く。

/** 金額欄の補助（money-input.ts が window に載せる）。 */
interface MoneyInputApi {
  /**
   * 金額欄の値を数値にする（画面のほかのスクリプト用）。
   * @param value - 入力値。
   * @returns 数値。数値でなければ 0。
   */
  toNumber(value: string | number | null | undefined): number;
}

interface Window {
  MoneyInput: MoneyInputApi;
}
