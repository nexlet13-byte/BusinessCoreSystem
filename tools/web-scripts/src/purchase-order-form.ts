// 発注の入力画面：明細行の追加・削除、商品を選んだときの単位・単価の反映、合計のプレビュー。
// マスタの選択（コード入力・虫眼鏡）は master-lookup.js。
// 税計算はここには書かず、サーバーの計算結果を表示する。
(function ($) {
  "use strict";

  /** 商品の単位1件（基準単位が先頭。単価は、その単位の仕入単価）。 */
  interface ProductUnit {
    name: string;
    conversionQuantity: number;
    unitPrice: number;
  }

  /** 商品を選んだときに受け取る、商品の情報（仕入用なので、単価は仕入単価）。 */
  interface ProductItem extends LookupItem {
    taxLabel: string;
    unit: string;
    unitPrice: number;
    units?: ProductUnit[];
    /** 主要単位の名称（最初に選ぶ単位。なければ基準単位）。 */
    primaryUnit?: string | null;
  }

  const $form = $("#purchaseOrderForm");
  const $body = $("#orderLines tbody");
  const maxLines = Number($form.data("maxLines"));
  let previewTimer: ReturnType<typeof setTimeout> | undefined;
  let previewRequest: JQuery.jqXHR | null = null;

  /**
   * 行の追加・削除で、name・id・検証メッセージの添字を 0 から振り直す。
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
          $el.attr("id", id.replace(/^Lines_\d+__/, "Lines_" + index + "__"));
        }
      });
    });
    $("#addLine").prop("disabled", $body.children("tr").length >= maxLines);
    $body.find(".js-remove-line").prop("disabled", $body.children("tr").length <= 1);
  }

  /**
   * 追加した行にも入力チェックが効くように、検証の設定を読み直す。
   */
  function reparseValidation(): void {
    $form.off(".validate").removeData("validator").removeData("unobtrusiveValidation");
    $.validator.unobtrusive.parse($form);
  }

  /**
   * 入力中の内容をサーバーに送り、合計欄を描き直す。
   */
  function preview(): void {
    if (previewRequest) {
      previewRequest.abort();
    }
    previewRequest = $.post($form.data("previewUrl") as string, $form.serialize())
      .done(function (html: string) {
        $("#totals").html(html);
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
  function schedulePreview(): void {
    clearTimeout(previewTimer);
    previewTimer = setTimeout(preview, 300);
  }

  /**
   * 明細行を1行追加して、コード欄にカーソルを移す。
   */
  function addLine(): void {
    const index = $body.children("tr").length;
    const html = $("#lineTemplate").html().replace(/__index__/g, String(index));
    $body.append($.parseHTML(html.trim()));
    reindex();
    reparseValidation();
    $body.children("tr").last().find(".js-lookup-code").trigger("focus");
  }

  /**
   * 単位の選択肢を作り直す。先頭は基準単位。最初に選ぶのは、主要単位（なければ基準単位）。
   * @param $row - 明細の行。
   * @param units - 単位の一覧。空なら選択肢を消す。
   * @param primaryUnit - 主要単位の名称（なければ基準単位）。
   */
  function fillUnits($row: JQuery, units: ProductUnit[], primaryUnit?: string | null): void {
    const $select = $row.find(".js-unit-select").empty();
    const chosen = Math.max(0, units.findIndex(function (unit) { return unit.name === primaryUnit; }));
    units.forEach(function (unit, index) {
      $("<option>", { value: unit.name, text: unit.name })
        .attr("data-conversion", unit.conversionQuantity).attr("data-price", unit.unitPrice)
        .prop("selected", index === chosen).appendTo($select);
    });
  }

  /**
   * 選んだ単位の換算数量と単価を入れる。基準単位（先頭）の換算数量は1で固定する。
   * @param $row - 明細の行。
   */
  function applyUnit($row: JQuery): void {
    const $select = $row.find(".js-unit-select");
    const $option = $select.find("option:selected");
    const $conversion = $row.find(".js-conversion");
    const many = $select.find("option").length > 1;
    const isBase = $option.index() === 0;
    $conversion.toggleClass("d-none", !many);
    $conversion.val($option.length ? $option.attr("data-conversion") ?? "" : "")
      .prop("readonly", isBase).toggleClass("bg-body-secondary", isBase);
    if ($option.length) {
      $row.find("input[name$='.UnitPrice']").val(Number($option.attr("data-price"))).trigger("money:format");
    }
  }

  /**
   * 画面を開いたとき、換算数量の欄の表示と固定（値は変えない）。
   * @param $row - 明細の行。
   */
  function syncUnit($row: JQuery): void {
    const $select = $row.find(".js-unit-select");
    const many = $select.find("option").length > 1;
    const isBase = $select.find("option:selected").index() <= 0;
    $row.find(".js-conversion").toggleClass("d-none", !many)
      .prop("readonly", isBase).toggleClass("bg-body-secondary", isBase);
  }

  $("#addLine").on("click", addLine);

  // 何も入力していない行は、登録の前に取り除く（1行は残す）。入力途中の行はそのままエラーにする。
  $form.on("click", "[type='submit']", function () {
    let removed = false;
    $body.children("tr").each(function () {
      const $row = $(this);
      const blank = $row.find(".js-lookup-code, input[name$='.Quantity'], input[name$='.UnitPrice']")
        .filter(function () { return (this as HTMLInputElement).value.trim() !== ""; }).length === 0;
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

  // 行を削除して、添字・入力チェック・合計を直す。
  $body.on("click", ".js-remove-line", function (event) {
    $(event.currentTarget as HTMLElement).closest("tr").remove();
    reindex();
    reparseValidation();
    schedulePreview();
  });

  // 商品を選んだら、税率・単位・仕入単価を反映する。
  $body.on("lookup:selected", ".js-lookup", function (event, product: ProductItem) {
    const $row = $(event.currentTarget as HTMLElement).closest("tr");
    $row.find(".js-tax").text(product.taxLabel);
    // 同じ商品を選び直しただけ（変更画面で Enter を押したなど）なら、選んだ単位・換算数量・単価はそのまま。
    if ($row.data("productId") === String(product.id)) {
      return;
    }
    $row.data("productId", String(product.id));
    fillUnits($row, product.units || [{ name: product.unit, conversionQuantity: 1, unitPrice: product.unitPrice }], product.primaryUnit);
    applyUnit($row);
    schedulePreview();
  });

  // 商品の選択を解除したら、税率・単位・換算数量を消す。
  $body.on("lookup:cleared", ".js-lookup", function (event) {
    const $row = $(event.currentTarget as HTMLElement).closest("tr");
    $row.find(".js-tax").text("");
    $row.removeData("productId");
    fillUnits($row, []);
    $row.find(".js-conversion").val("").addClass("d-none");
    schedulePreview();
  });

  // 単位を変えると、換算数量と単価が連動する。
  $body.on("change", ".js-unit-select", function (event) {
    applyUnit($(event.currentTarget as HTMLElement).closest("tr"));
    schedulePreview();
  });

  // 換算数量を直したら、選んだ単位の基準単位あたりの単価で、単価を計算し直す（計算はサーバーで行う）。
  $body.on("input", ".js-conversion", function (event) {
    const input = event.currentTarget as HTMLInputElement;
    const $row = $(input).closest("tr");
    const $option = $row.find(".js-unit-select option:selected");
    const conversion = Number(input.value);
    const price = Number($option.attr("data-price"));
    const baseConversion = Number($option.attr("data-conversion"));
    if (conversion > 0 && price >= 0 && baseConversion > 0) {
      $.getJSON($form.data("priceUrl") as string, { price: price, conversion: baseConversion, newConversion: conversion })
        .done(function (value: number | string) {
          // 応答を待つ間に、換算数量がさらに変わっていたら、使わない。
          if (Number($row.find(".js-conversion").val()) === conversion) {
            $row.find("input[name$='.UnitPrice']").val(Number(value)).trigger("money:format");
            schedulePreview();
          }
        });
    }
  });

  // 数量・単価を打ったら合計を計算し直す。仕入先・発注日が変わると、端数処理と税率が変わる。
  $body.on("input", ".js-amount", schedulePreview);
  $form.on("lookup:selected lookup:cleared", ".js-supplier", schedulePreview);
  $form.on("change", ".js-order-date", schedulePreview);

  // 画面を開いた時点の商品を覚えておく（同じ商品の選び直しと、別の商品への変更を見分ける）。
  $body.children("tr").each(function () {
    $(this).data("productId", $(this).find(".js-lookup-id").val() || "");
    syncUnit($(this));
  });

  reindex();
})(jQuery);
