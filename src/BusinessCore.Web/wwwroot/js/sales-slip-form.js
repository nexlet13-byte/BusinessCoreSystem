// 出荷の入力画面：出荷数量や出荷日が変わったら、サーバーで合計と消費税を計算し直す。
(function ($) {
  "use strict";

  var $form = $("#salesSlipForm");
  var timer = null;
  var request = null;

  function preview() {
    if (request) {
      request.abort();
    }
    request = $.post($form.data("previewUrl"), $form.serialize())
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

  function schedule() {
    clearTimeout(timer);
    timer = setTimeout(preview, 300);
  }

  // 納品日は出荷日より前にしない。
  $form.on("change", ".js-shipment-date", function () {
    var $delivery = $form.find(".js-delivery-date");
    if (this.value && $delivery.val() < this.value) {
      $delivery.val(this.value);
    }
  });

  $form.on("input change", ".js-recalculate", schedule);
  $form.on("change", ".js-tax-adjust", schedule);
})(jQuery);
