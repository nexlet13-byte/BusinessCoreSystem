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

/** マスタの検索欄の補助（master-lookup.js が window に載せる）。 */
interface MasterLookupApi {
  /**
   * 検索欄（.js-lookup）のコードを、サーバーで引いて確定する。
   * @param $field - 検索欄。
   * @returns 確定できたら true、該当なし・空なら false になる Promise。
   */
  resolve($field: JQuery): JQuery.Promise<boolean>;
}

interface Window {
  MoneyInput: MoneyInputApi;
  MasterLookup: MasterLookupApi;
}
