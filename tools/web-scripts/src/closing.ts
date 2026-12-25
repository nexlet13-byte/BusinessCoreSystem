// 請求締めの画面：全選択・全解除と、選んだ請求先の件数・今回請求額の合計の表示。
(function ($) {
  "use strict";

  const $all = $<HTMLInputElement>(".js-close-all");
  // 締められない行（disabled）は、数えないし、全選択の対象にもしない。
  const $targets = $<HTMLInputElement>(".js-close-target:enabled");

  /**
   * 選択の状態に合わせて、件数と合計、見出しのチェック、締めるボタンを更新する。
   */
  function update(): void {
    const $checked = $targets.filter(":checked");
    const total = $checked.toArray().reduce(function (sum, input) {
      return sum + Number(input.dataset["amount"]);
    }, 0);
    $("#closeSummary").text("選択：" + $checked.length + " 件　今回請求額の合計：" + total.toLocaleString("ja-JP") + " 円");
    $all.prop("checked", $targets.length > 0 && $checked.length === $targets.length);
    // 一部だけ選んでいる場合は、見出しを「中間」の表示にする。
    $all.prop("indeterminate", $checked.length > 0 && $checked.length < $targets.length);
    $(".js-close-submit").prop("disabled", $checked.length === 0);
  }

  // 見出しのチェックで、全選択・全解除。
  $all.on("change", function () {
    $targets.prop("checked", this.checked);
    update();
  });

  $targets.on("change", update);

  if ($all.length) {
    update();
  }
})(jQuery);
