// 金額・単価の入力欄（.js-money）：フォーカスが外れたらカンマ区切りにし、入力中はカンマを外す。
// カンマが付いたまま送信してよい（サーバーは桁区切りのある数値を受け取れる）。
// 画面のスクリプトで値を読むときは window.MoneyInput.toNumber を使う。値を入れたら "money:format" を発生させる。
(function ($) {
  "use strict";

  const SELECTOR = "input.js-money";

  /**
   * カンマを外し、全角の数字や記号を半角にする。
   * @param value - 入力値。
   * @returns カンマのない文字列。
   */
  function plain(value: string | number | null | undefined): string {
    // 全角の数字や記号で打っても、半角にする。
    return String(value == null ? "" : value).normalize("NFKC").replace(/,/g, "").trim();
  }

  /**
   * 3桁ごとにカンマを入れる。
   * @param value - 入力値。
   * @returns カンマ区切りの文字列。
   */
  function withCommas(value: string | number | null | undefined): string {
    const text = plain(value);
    const match = /^(-?)(\d+)(\.\d*)?$/.exec(text);
    // 数値でないものは、そのまま残して入力チェックに任せる。
    if (!match) {
      return text;
    }
    const [, sign = "", integer = "", fraction = ""] = match;
    return sign + integer.replace(/\B(?=(\d{3})+$)/g, ",") + fraction;
  }

  /**
   * 入力中でない欄を、カンマ区切りにする。
   * @param element - 金額の入力欄。
   */
  function format(element: HTMLInputElement): void {
    if (element !== document.activeElement) {
      element.value = withCommas(element.value);
    }
  }

  /**
   * 画面のすべての金額欄を、カンマ区切りにする。
   */
  function formatAll(): void {
    $<HTMLInputElement>(SELECTOR).each(function () { format(this); });
  }

  // 入力を始めるときは、カンマを外す。
  $(document).on("focus", SELECTOR, function (event) {
    const input = event.currentTarget as HTMLInputElement;
    if (!input.readOnly) {
      input.value = plain(input.value);
    }
  });
  // 入力を終えたら、カンマを付ける。
  $(document).on("blur", SELECTOR, function (event) {
    const input = event.currentTarget as HTMLInputElement;
    input.value = withCommas(input.value);
  });
  $(document).on("money:format", SELECTOR, function (event) { format(event.currentTarget as HTMLInputElement); });
  // 合計欄の描き直しや、サーバーで計算した単価の反映のあと。
  $(document).ajaxComplete(formatAll);

  // 範囲の入力チェックは、カンマを外した値で行う。
  if ($.validator) {
    (["range", "min", "max"] as const).forEach(function (name) {
      const original = $.validator.methods[name]!;
      $.validator.methods[name] = function (this: JQueryValidation.Validator, value: string, element: HTMLElement, param: never) {
        return original.call(this, $(element).is(SELECTOR) ? plain(value) : value, element, param) as boolean;
      };
    });
  }

  window.MoneyInput = {
    toNumber: function (value) { return Number(plain(value)) || 0; }
  };

  formatAll();
})(jQuery);
