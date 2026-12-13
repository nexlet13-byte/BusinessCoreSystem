// 伝票入力の補助（全画面で読み込む）。
// 1. 区分のコード入力：<select class="js-category"> の隣の .js-category-code にコードを打つと選択する。
// 2. 取引状況：<div id="customerBalance" data-url> に、選んだ得意先の売掛残高などを表示する。
(function ($) {
  "use strict";

  /**
   * コードを比較用に整える（全角を半角に、前後の空白を除き、大文字にする）。
   * @param {string} code 入力されたコード。
   * @returns {string} 整えたコード。
   */
  function normalize(code) {
    return (code || "").normalize("NFKC").trim().toUpperCase();
  }

  /**
   * 区分の選択肢から、コードが一致するものを探す。
   * "7" でも "07" に一致させる。
   * @param {jQuery} $select 区分の select。
   * @param {string} code 入力されたコード。
   * @returns {jQuery} 一致した option（なければ空）。
   */
  function findOption($select, code) {
    var key = normalize(code).replace(/^0+(?=.)/, "");
    return $select.find("option").filter(function () {
      return String($(this).data("code")).toUpperCase().replace(/^0+(?=.)/, "") === key;
    }).first();
  }

  /**
   * 選択中の区分のコードを、隣の入力欄に表示する。
   * @param {jQuery} $select 区分の select。
   */
  function showCode($select) {
    $select.closest(".input-group").find(".js-category-code").val($select.find("option:selected").data("code"));
  }

  // 区分のコードを打ったら、select を選び直す。
  $(document).on("change", ".js-category-code", function () {
    var $select = $(this).closest(".input-group").find("select.js-category");
    var $option = findOption($select, this.value);
    if ($option.length && !$option.prop("selected")) {
      $select.val($option.val()).trigger("change");
    }
    showCode($select); // 該当がなければ、元の区分のコードに戻す
  });

  // select で区分を選んだら、コード欄を合わせる。
  $(document).on("change", "select.js-category", function () {
    showCode($(this));
  });

  var $balance = $("#customerBalance");

  /**
   * 得意先の取引状況を読み込んで表示する。
   * @param {number|string|null} customerId 得意先の Id。空なら表示を消す。
   */
  function loadBalance(customerId) {
    if (!customerId) {
      $balance.empty();
      return;
    }
    $.get($balance.data("url"), { customerId: customerId })
      .done(function (html) { $balance.html(html); })
      .fail(function () { $balance.empty(); });
  }

  if ($balance.length) {
    $(document).on("lookup:selected", ".js-customer", function (event, item) { loadBalance(item.id); });
    $(document).on("lookup:cleared", ".js-customer", function () { loadBalance(null); });
    // 画面を開いた時点で得意先が決まっている場合。
    loadBalance($balance.data("customerId") || $(".js-customer .js-lookup-id").val());
  }
})(jQuery);
