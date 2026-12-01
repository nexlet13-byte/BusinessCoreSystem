// 伝票入力の補助（全画面で読み込む）。
// 1. 区分のコード入力：<select class="js-category"> の隣の .js-category-code にコードを打つと選択する。
// 2. 取引状況：<div id="customerBalance" data-url> に、選んだ得意先の売掛残高などを表示する。
(function ($) {
  "use strict";

  function normalize(code) {
    return (code || "").normalize("NFKC").trim().toUpperCase();
  }

  // "7" でも "07" に一致させる。
  function findOption($select, code) {
    var key = normalize(code).replace(/^0+(?=.)/, "");
    return $select.find("option").filter(function () {
      return String($(this).data("code")).toUpperCase().replace(/^0+(?=.)/, "") === key;
    }).first();
  }

  function showCode($select) {
    $select.closest(".input-group").find(".js-category-code").val($select.find("option:selected").data("code"));
  }

  $(document).on("change", ".js-category-code", function () {
    var $select = $(this).closest(".input-group").find("select.js-category");
    var $option = findOption($select, this.value);
    if ($option.length && !$option.prop("selected")) {
      $select.val($option.val()).trigger("change");
    }
    showCode($select); // 該当がなければ、元の区分のコードに戻す
  });

  $(document).on("change", "select.js-category", function () {
    showCode($(this));
  });

  var $balance = $("#customerBalance");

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
