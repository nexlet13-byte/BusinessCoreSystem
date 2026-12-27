// 開始在庫の入力画面：明細行の追加・削除と、評価額の合計の表示。
(function ($) {
  "use strict";

  const $form = $("#openingForm");
  const $body = $("#openingLines tbody");
  const maxLines = Number($form.data("maxLines"));

  /**
   * 行の追加・削除で、name・id の添字を 0 から振り直す。
   * （ASP.NET Core のモデルバインドは、添字が連続していないと途中で打ち切るため）
   */
  function reindex(): void {
    $body.children("tr").each(function (index, row) {
      $(row).find("[name], [id], [data-valmsg-for]").each(function (_i, el) {
        const $el = $(el);
        ["name", "data-valmsg-for"].forEach(function (attr) {
          const value = $el.attr(attr);
          if (value) {
            $el.attr(attr, value.replace(/Lines\[[^\]]*\]/, "Lines[" + index + "]"));
          }
        });
        const id = $el.attr("id");
        if (id) {
          $el.attr("id", id.replace(/^Lines_[^_]*__/, "Lines_" + index + "__"));
        }
      });
    });
    $("#addLine").prop("disabled", $body.children("tr").length >= maxLines);
    $body.find(".js-remove-line").prop("disabled", $body.children("tr").length <= 1);
  }

  /**
   * 評価額の合計を表示する。
   */
  function total(): void {
    const sum = $body.find<HTMLInputElement>(".js-amount").toArray().reduce(function (acc, input) {
      return acc + window.MoneyInput.toNumber(input.value);
    }, 0);
    $("[data-total=opening]").text(sum.toLocaleString("ja-JP") + " 円");
  }

  // 行を追加して、商品のコード欄にカーソルを移す。
  $("#addLine").on("click", function () {
    const index = $body.children("tr").length;
    $body.append($.parseHTML($("#lineTemplate").html().replace(/__index__/g, String(index)).trim()));
    reindex();
    $body.children("tr").last().find(".js-lookup-code").trigger("focus").trigger("select");
  });

  // 行を削除して、添字と合計を直す。
  $body.on("click", ".js-remove-line", function (event) {
    $(event.currentTarget as HTMLElement).closest("tr").remove();
    reindex();
    total();
  });

  $body.on("input", ".js-amount", total);

  reindex();
  total();
  $body.find(".js-lookup-code").first().trigger("focus");
})(jQuery);
