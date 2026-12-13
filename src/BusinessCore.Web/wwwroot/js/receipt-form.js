// 入金の入力画面：明細行の追加・削除、合計の表示、税区分の欄の表示切り替え。
(function ($) {
  "use strict";

  var $form = $("#receiptForm");
  var $body = $("#receiptLines tbody");
  var maxLines = Number($form.data("maxLines"));

  /**
   * 行の追加・削除で、name・id の添字を 0 から振り直す。
   */
  function reindex() {
    $body.children("tr").each(function (index) {
      $(this).find("[name], [id], [data-valmsg-for]").each(function () {
        var $el = $(this);
        ["name", "data-valmsg-for"].forEach(function (attr) {
          var value = $el.attr(attr);
          if (value) {
            $el.attr(attr, value.replace(/Lines\[[^\]]*\]/, "Lines[" + index + "]"));
          }
        });
        var id = $el.attr("id");
        if (id) {
          $el.attr("id", id.replace(/^Lines_[^_]*__/, "Lines_" + index + "__"));
        }
      });
    });
    $("#addLine").prop("disabled", $body.children("tr").length >= maxLines);
    $body.find(".js-remove-line").prop("disabled", $body.children("tr").length <= 1);
  }

  /**
   * 明細の金額の合計を表示する。
   */
  function total() {
    var sum = $body.find(".js-amount").toArray().reduce(function (acc, input) {
      return acc + window.MoneyInput.toNumber(input.value);
    }, 0);
    $("[data-total=receipt]").text(sum.toLocaleString("ja-JP") + " 円");
  }

  // 行を追加して、区分のコード欄にカーソルを移す。
  $("#addLine").on("click", function () {
    var index = $body.children("tr").length;
    $body.append($.parseHTML($.trim($("#lineTemplate").html().replace(/__index__/g, index))));
    reindex();
    $body.children("tr").last().find(".js-category-code").trigger("focus").trigger("select");
  });

  // 行を削除して、添字と合計を直す。
  $body.on("click", ".js-remove-line", function () {
    $(this).closest("tr").remove();
    reindex();
    total();
  });

  // 課税の区分のときだけ、税区分の欄を表示する。
  $body.on("change", ".js-category", function () {
    var taxed = String($(this).find("option:selected").data("taxed")) === "1";
    $(this).closest("tr").find(".js-tax-select").toggleClass("invisible", !taxed);
  });

  $body.on("input", ".js-amount", total);

  reindex();
  total();
  $form.find(".js-customer .js-lookup-code").trigger("focus");
})(jQuery);
