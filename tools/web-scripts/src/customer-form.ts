// 得意先の入力画面：締め方と入金予定の決め方に応じて、使う欄だけを表示する。
// 請求先を変えたときは、移らない残高と伝票の警告を表示する。
(function ($) {
  "use strict";

  // 画面の select の値。C# の ClosingSchedule.PerTransaction（都度締め）と PaymentTermType.DaysAfterClosing（締日から○日後）。
  const PER_TRANSACTION = "2";
  const DAYS_AFTER_CLOSING = "2";

  /**
   * 締め方と入金予定の決め方の選択に合わせて、入力欄の表示を切り替える。
   */
  function update(): void {
    const perTransaction = $(".js-closing-type").val() === PER_TRANSACTION;
    const daysAfter = $(".js-payment-term").val() === DAYS_AFTER_CLOSING;
    $(".js-closing-days").toggleClass("d-none", perTransaction);
    $(".js-payment-month").toggleClass("d-none", daysAfter);
    $(".js-payment-days").toggleClass("d-none", !daysAfter);
  }

  /**
   * 請求先が保存されている値と違う場合だけ、警告を表示する。
   */
  function updateBillingWarning(): void {
    const $warning = $(".js-billing-warning");
    // data() は数値らしい文字列を数値にする。元の判定（空・0 は空文字扱い）のまま || で扱う。
    const original = $warning.data("original") as string | number | undefined;
    const changed = String(original || "") !== $(".js-billing .js-lookup-id").val();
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
