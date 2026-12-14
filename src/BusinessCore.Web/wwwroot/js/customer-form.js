// 得意先の入力画面：締め方と入金予定の決め方に応じて、使う欄だけを表示する。
// 請求先を変えたときは、移らない残高と伝票の警告を表示する。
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

  /**
   * 請求先が保存されている値と違う場合だけ、警告を表示する。
   */
  function updateBillingWarning() {
    var $warning = $(".js-billing-warning");
    var changed = String($warning.data("original") || "") !== $(".js-billing .js-lookup-id").val();
    $warning.toggleClass("d-none", !changed);
  }

  $(".js-closing-type, .js-payment-term").on("change", update);
  // 請求先を選んだ・消したら、警告を出し直す。
  $(".js-billing").on("lookup:selected lookup:cleared", updateBillingWarning);
  update();
  if ($(".js-billing-warning").length) {
    updateBillingWarning();
  }
})(jQuery);
