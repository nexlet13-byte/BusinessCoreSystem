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

/** 検索画面の1件分のデータ（種類によって、追加の項目がある）。 */
interface LookupItem {
  id: number;
  code: string;
  name: string;
}

/** 検索の応答（/Lookup/Search の JSON）。 */
interface SearchResult {
  items: LookupItem[];
  totalCount: number;
  page: number;
  totalPages: number;
  hasPrevious: boolean;
  hasNext: boolean;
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

declare namespace JQueryValidation {
  interface ValidatorStatic {
    /** jquery.validate.unobtrusive.js が足す、data-val-* 属性からの検証設定。 */
    unobtrusive: {
      /**
       * 指定したフォーム・要素の data-val-* 属性を読んで、検証の設定を作り直す。
       * @param selector - 対象のフォーム（または要素）。
       */
      parse(selector: JQuery | Element | string): void;
    };
  }
}

interface Window {
  MoneyInput: MoneyInputApi;
  MasterLookup: MasterLookupApi;
}
