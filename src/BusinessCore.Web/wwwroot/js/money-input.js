// 金額・単価の入力欄（.js-money）：フォーカスが外れたらカンマ区切りにし、入力中はカンマを外す。
// カンマが付いたまま送信してよい（サーバーは桁区切りのある数値を受け取れる）。
// 画面のスクリプトで値を読むときは window.MoneyInput.toNumber を使う。値を入れたら "money:format" を発生させる。
(function ($) {
  "use strict";

  var SELECTOR = "input.js-money";

  /**
   * カンマを外し、全角の数字や記号を半角にする。
   * @param {string|number|null|undefined} value 入力値。
   * @returns {string} カンマのない文字列。
   */
  function plain(value) {
    // 全角の数字や記号で打っても、半角にする。
    return String(value == null ? "" : value).normalize("NFKC").replace(/,/g, "").trim();
  }

  /**
   * 3桁ごとにカンマを入れる。
   * @param {string|number|null|undefined} value 入力値。
   * @returns {string} カンマ区切りの文字列。
   */
  function withCommas(value) {
    var text = plain(value);
    var match = /^(-?)(\d+)(\.\d*)?$/.exec(text);
    // 数値でないものは、そのまま残して入力チェックに任せる。
    return match ? match[1] + match[2].replace(/\B(?=(\d{3})+$)/g, ",") + (match[3] || "") : text;
  }

  /**
   * 入力中でない欄を、カンマ区切りにする。
   * @param {HTMLInputElement} element 金額の入力欄。
   */
  function format(element) {
    if (element !== document.activeElement) {
      element.value = withCommas(element.value);
    }
  }

  /**
   * 画面のすべての金額欄を、カンマ区切りにする。
   */
  function formatAll() {
    $(SELECTOR).each(function () { format(this); });
  }

  // 入力を始めるときは、カンマを外す。
  $(document).on("focus", SELECTOR, function () {
    if (!this.readOnly) {
      this.value = plain(this.value);
    }
  });
  // 入力を終えたら、カンマを付ける。
  $(document).on("blur", SELECTOR, function () {
    this.value = withCommas(this.value);
  });
  $(document).on("money:format", SELECTOR, function () { format(this); });
  // 合計欄の描き直しや、サーバーで計算した単価の反映のあと。
  $(document).ajaxComplete(formatAll);

  // 範囲の入力チェックは、カンマを外した値で行う。
  if ($.validator) {
    ["range", "min", "max"].forEach(function (name) {
      var original = $.validator.methods[name];
      $.validator.methods[name] = function (value, element, param) {
        return original.call(this, $(element).is(SELECTOR) ? plain(value) : value, element, param);
      };
    });
  }

  window.MoneyInput = {
    /**
     * 金額欄の値を数値にする（画面のほかのスクリプト用）。
     * @param {string|number|null|undefined} value 入力値。
     * @returns {number} 数値。数値でなければ 0。
     */
    toNumber: function (value) { return Number(plain(value)) || 0; }
  };

  formatAll();
})(jQuery);
