// 得意先の入力画面：締め方と入金予定の決め方に応じて、使う欄だけを表示する。
(function ($) {
  "use strict";

  /**
   * 締め方と入金予定の決め方の選択に合わせて、入力欄の表示を切り替える。
   */
  function update() {
    var perTransaction = $(".js-closing-type").val() === "2";
    var daysAfter = $(".js-payment-term").val() === "2";
    $(".js-closing-days").toggleClass("d-none", perTransaction);
    $(".js-payment-month").toggleClass("d-none", daysAfter);
    $(".js-payment-days").toggleClass("d-none", !daysAfter);
  }

  $(".js-closing-type, .js-payment-term").on("change", update);
  update();
})(jQuery);
