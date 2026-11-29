// 受注の入力画面：明細行の追加・削除、商品を選んだときの単価の反映、合計のプレビュー。
// 税計算はここには書かず、サーバーの計算結果を表示する。
(function ($) {
  "use strict";

  var $form = $("#salesOrderForm");
  var $body = $("#orderLines tbody");
  var maxLines = Number($form.data("maxLines"));
  var previewTimer = null;
  var previewRequest = null;

  // 行の追加・削除で、name・id・検証メッセージの添字を 0 から振り直す。
  // （ASP.NET Core のモデルバインドは、添字が連続していないと途中で打ち切るため）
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
          $el.attr("id", id.replace(/^Lines_\d+__/, "Lines_" + index + "__"));
        }
      });
    });
    $("#addLine").prop("disabled", $body.children("tr").length >= maxLines);
    $body.find(".js-remove-line").prop("disabled", $body.children("tr").length <= 1);
  }

  // 追加した行にも入力チェックが効くように、検証の設定を読み直す。
  function reparseValidation() {
    $form.removeData("validator").removeData("unobtrusiveValidation");
    $.validator.unobtrusive.parse($form);
  }

  function addLine() {
    var index = $body.children("tr").length;
    var html = $("#lineTemplate").html().replace(/__index__/g, index);
    $body.append($.parseHTML($.trim(html)));
    reindex();
    reparseValidation();
    $body.children("tr").last().find(".js-product").trigger("focus");
  }

  // 商品の単位・税率を表示する。applyPrice が true なら標準単価も入れる。
  function showProduct($row, applyPrice) {
    var productId = $row.find(".js-product").val();
    if (!productId) {
      $row.find(".js-unit, .js-tax").text("");
      return;
    }
    $.getJSON($form.data("lookupUrl"), { productId: productId })
      .done(function (product) {
        // 応答を待つ間に別の商品が選ばれていたら、古い応答は捨てる。
        if ($row.find(".js-product").val() !== String(product.id)) {
          return;
        }
        $row.find(".js-unit").text(product.unit);
        $row.find(".js-tax").text(product.taxLabel);
        if (applyPrice) {
          $row.find("input[name$='.UnitPrice']").val(product.unitPrice);
          schedulePreview();
        }
      })
      .fail(function () {
        $row.find(".js-unit, .js-tax").text("取得できません");
      });
  }

  function preview() {
    if (previewRequest) {
      previewRequest.abort();
    }
    // フォーム全体（偽造防止トークンを含む）を送り、合計欄の HTML を受け取る。
    previewRequest = $.post($form.data("previewUrl"), $form.serialize())
      .done(function (html) {
        // 合計欄を描き直しても、消費税の入力中のカーソル位置は保つ。
        var active = document.activeElement;
        var focused = active && $.contains(document.getElementById("totals"), active) ? active.name : null;
        $("#totals").html(html);
        if (focused) {
          $("#totals").find("[name='" + focused + "']").trigger("focus").trigger("select");
        }
      })
      .fail(function (xhr, status) {
        if (status !== "abort") {
          $("#totals").html($("<p>", { "class": "text-danger small", text: "合計を計算できませんでした。" }));
        }
      });
  }

  function schedulePreview() {
    clearTimeout(previewTimer);
    previewTimer = setTimeout(preview, 300);
  }

  $("#addLine").on("click", addLine);

  $body.on("click", ".js-remove-line", function () {
    $(this).closest("tr").remove();
    reindex();
    reparseValidation();
    schedulePreview();
  });

  $body.on("change", ".js-product", function () {
    showProduct($(this).closest("tr"), true);
    schedulePreview();
  });

  $body.on("input", ".js-amount", schedulePreview);
  // 受注日（税率）と得意先（計算単位・丸め方）が変わると、合計も変わる。
  $form.on("change", ".js-order-date, [name='CustomerId']", schedulePreview);
  $form.on("change", ".js-tax-adjust", schedulePreview);

  // 初期表示（編集・入力エラーの再表示）では、単価を上書きせず単位と税率だけ表示する。
  $body.children("tr").each(function () {
    showProduct($(this), false);
  });
  reindex();
})(jQuery);
