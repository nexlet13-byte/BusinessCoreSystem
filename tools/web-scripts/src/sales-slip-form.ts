// 出荷の入力画面：出荷数量や出荷日が変わったら、サーバーで合計と消費税を計算し直す。
(function ($) {
  "use strict";

  const $form = $("#salesSlipForm");
  let timer: ReturnType<typeof setTimeout> | undefined;
  let request: JQuery.jqXHR | null = null;

  /**
   * 入力中の内容をサーバーに送り、合計欄を描き直す。
   */
  function preview(): void {
    if (request) {
      request.abort();
    }
    request = $.post($form.data("previewUrl") as string, $form.serialize())
      .done(function (html: string) {
        // 合計欄を描き直しても、消費税の入力中のカーソル位置は保つ。
        const active = document.activeElement;
        const focused = active instanceof HTMLInputElement && $.contains(document.getElementById("totals")!, active) ? active.name : null;
        $("#totals").html(html);
        if (focused) {
          $("#totals").find("[name='" + focused + "']").trigger("focus").trigger("select");
        }
      })
      .fail(function (_xhr, status) {
        if (status !== "abort") {
          $("#totals").empty().append($("<p>", { "class": "text-danger small", text: "合計を計算できませんでした。" }));
        }
      });
  }

  /**
   * 入力が止まってから、合計を計算し直す（続けて打つ間は呼ばない）。
   */
  function schedule(): void {
    clearTimeout(timer);
    timer = setTimeout(preview, 300);
  }

  // 納品日は出荷日より前にしない。
  $form.on("change", ".js-shipment-date", function (event) {
    const shipment = event.currentTarget as HTMLInputElement;
    const $delivery = $form.find(".js-delivery-date");
    if (shipment.value && ($delivery.val() as string) < shipment.value) {
      $delivery.val(shipment.value);
    }
  });

  // 出荷の単位を変えたら、今の出荷数量（基準単位）を新しい単位に換算し直す。
  // 端数なく表せない（小数第2位まで）ときは、入力し直してもらうため空にする。
  $form.on("change", ".js-ship-unit", function (event) {
    const $select = $(event.currentTarget as HTMLElement);
    const $row = $select.closest("tr");
    const $quantity = $row.find("input[name$='.Quantity']");
    const before = Number($select.attr("data-conversion"));
    const after = Number($select.find("option:selected").attr("data-conversion"));
    const base = Number($quantity.val()) * before;
    const converted = base / after;
    const exact = $quantity.val() !== "" && Math.abs(converted * 100 - Math.round(converted * 100)) < 1e-6;
    $quantity.val(exact ? Math.round(converted * 100) / 100 : "");
    $select.attr("data-conversion", after);
  });

  // 数量や調整額が変わったら、合計を計算し直す。
  $form.on("input change", ".js-recalculate", schedule);
  $form.on("change", ".js-tax-adjust", schedule);
})(jQuery);
