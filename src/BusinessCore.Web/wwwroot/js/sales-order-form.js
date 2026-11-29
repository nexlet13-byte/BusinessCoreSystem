// 受注の入力画面：明細行の追加・削除、商品を選んだときの単価の反映、合計のプレビュー。
// マスタの選択（コード入力・虫眼鏡）は master-lookup.js。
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
    $form.off(".validate").removeData("validator").removeData("unobtrusiveValidation");
    $.validator.unobtrusive.parse($form);
  }

  function addLine() {
    var index = $body.children("tr").length;
    var html = $("#lineTemplate").html().replace(/__index__/g, index);
    $body.append($.parseHTML($.trim(html)));
    reindex();
    reparseValidation();
    $body.children("tr").last().find(".js-lookup-code").trigger("focus");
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

  // 何も入力していない行は、登録の前に取り除く（1行は残す）。入力途中の行はそのままエラーにする。
  $form.on("click", "[type='submit']", function () {
    var removed = false;
    $body.children("tr").each(function () {
      var $row = $(this);
      var blank = $row.find(".js-lookup-code, input[name$='.Quantity'], input[name$='.UnitPrice']")
        .filter(function () { return this.value.trim() !== ""; }).length === 0;
      if (blank && $body.children("tr").length > 1) {
        $row.remove();
        removed = true;
      }
    });
    if (removed) {
      reindex();
      reparseValidation();
    }
  });

  // 納入先：マスタを選んだら名称や住所を入れる。得意先を変えたら入れ直す。
  // Enter 移動では、入力の要らない欄を飛ばす（data-enter-skip）。
  function updateDeliverySkip() {
    var selected = $form.find("[name='DeliveryDestinationId']").val() !== "";
    var named = $form.find("[name='DeliveryName']").val().trim() !== "";
    $form.find("[name='DeliveryName']").attr("data-enter-skip", selected ? "" : null);
    $form.find(".js-delivery-detail").attr("data-enter-skip", selected || !named ? "" : null);
  }

  function fillDelivery(item) {
    $form.find("[name='DeliveryName']").val(item ? item.name : "");
    $form.find("[name='DeliveryPostalCode']").val(item ? item.postalCode : "");
    $form.find("[name='DeliveryAddress']").val(item ? item.address : "");
    $form.find("[name='DeliveryPhone']").val(item ? item.phone : "");
    updateDeliverySkip();
  }

  $form.on("lookup:selected", ".js-destination", function (event, item) {
    fillDelivery(item);
  });
  $form.on("lookup:cleared", ".js-destination", function () {
    fillDelivery(null);
  });
  $form.on("input", ".js-delivery", updateDeliverySkip);
  $form.on("lookup:selected lookup:cleared", ".js-customer", function () {
    var $destination = $form.find(".js-destination");
    if ($destination.find(".js-lookup-id").val()) {
      $destination.find(".js-lookup-id").val("");
      $destination.find(".js-lookup-code").val("").removeData("resolved");
      $destination.find(".js-lookup-name").text("").removeAttr("title");
      fillDelivery(null);
    }
  });
  updateDeliverySkip();

  // 新規登録は、得意先コードから打ち始められるようにする。
  if (!$form.find("[name='CustomerId']").val()) {
    $form.find(".js-customer .js-lookup-code").trigger("focus");
  }

  $body.on("click", ".js-remove-line", function () {
    $(this).closest("tr").remove();
    reindex();
    reparseValidation();
    schedulePreview();
  });

  // 商品を選んだら、単位・税率・標準単価を反映する。
  $body.on("lookup:selected", ".js-lookup", function (event, product) {
    var $row = $(this).closest("tr");
    $row.find(".js-unit").text(product.unit);
    $row.find(".js-tax").text(product.taxLabel);
    $row.find("input[name$='.UnitPrice']").val(product.unitPrice);
    schedulePreview();
  });

  $body.on("lookup:cleared", ".js-lookup", function () {
    $(this).closest("tr").find(".js-unit, .js-tax").text("");
    schedulePreview();
  });

  $body.on("input", ".js-amount", schedulePreview);
  // 受注日（税率）と得意先（計算単位・丸め方）が変わると、合計も変わる。
  $form.on("change", ".js-order-date", schedulePreview);
  $form.on("lookup:selected lookup:cleared", ".js-customer", schedulePreview);
  $form.on("change", ".js-tax-adjust", schedulePreview);

  reindex();
})(jQuery);
