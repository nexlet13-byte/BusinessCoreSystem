// 受注の入力画面：明細行の追加・削除、商品を選んだときの単価の反映、合計のプレビュー。
// マスタの選択（コード入力・虫眼鏡）は master-lookup.js。
// 税計算はここには書かず、サーバーの計算結果を表示する。（例外：税込単価の商品を輸出免税の取引に入れたときの、単価の初期値の税抜への換算だけは、受注日の税率で行う。）
(function ($) {
  "use strict";

  // 画面に渡る区分の値。C# の列挙型の値と同じにする（変えるときは両方を直す）。
  /** 区分の動き（C# の LineBehavior。data-behavior で渡る）。 */
  const LineBehavior = { Sample: "3", Return: "6", AmountAdjust: "8", TaxAdjust: "9" } as const;
  /** 税区分（C# の TaxCategory。税区分の select の value）。 */
  const TaxCategory = { Standard: "1", Reduced: "2", ExportExempt: "3" } as const;

  /** 税率表の1件（適用開始日と、その日からの税率）。 */
  interface TaxRateEntry {
    from: string;
    standard: number;
    reduced?: number | null;
  }

  /** 商品の単位1件（基準単位が先頭）。 */
  interface ProductUnit {
    name: string;
    conversionQuantity: number;
    unitPrice: number;
  }

  /** 商品を選んだときに受け取る、商品の情報。 */
  interface ProductItem extends LookupItem {
    taxLabel: string;
    isTaxable?: boolean;
    isTaxInclusive?: boolean;
    taxCategory: number;
    unit: string;
    unitPrice: number;
    units?: ProductUnit[];
    /** 主要単位の名称（最初に選ぶ単位。なければ基準単位）。 */
    primaryUnit?: string | null;
  }

  /** 納入先を選んだときに受け取る、納入先の情報。 */
  interface DestinationItem extends LookupItem {
    postalCode: string;
    address: string;
    phone: string;
  }

  /** 得意先を選んだときに受け取る、得意先の情報。 */
  interface CustomerItem extends LookupItem {
    isExportTrade?: boolean;
  }

  const $form = $("#salesOrderForm");
  const $body = $("#orderLines tbody");
  const maxLines = Number($form.data("maxLines"));
  let previewTimer: ReturnType<typeof setTimeout> | undefined;
  let previewRequest: JQuery.jqXHR | null = null;
  const $exportTrade = $form.find(".js-export-trade");

  /**
   * 輸出免税の取引にチェックが入っているか。
   * @returns 輸出免税の取引なら true。
   */
  function isExportTrade(): boolean {
    return $exportTrade.prop("checked") === true;
  }

  /**
   * 商品の行の税の表示を、取引に合わせる。輸出免税の取引で、商品が課税（標準・軽減）なら「免税」。
   * 実際の区分はサーバーが決める（ここは表示だけ）。
   * @param $row - 明細の行。
   */
  function showTax($row: JQuery): void {
    const $tax = $row.find(".js-tax");
    $tax.text(isExportTrade() && String($tax.data("taxable")) === "true" ? "免税" : ($tax.data("label") as string | undefined) || "");
  }

  // 税率表（適用開始日ごとの標準・軽減の税率）。サーバーが画面に埋め込む。
  const taxRates = (function (): TaxRateEntry[] {
    const json = $("#taxRates").text();
    return json ? JSON.parse(json) as TaxRateEntry[] : [];
  }());

  /**
   * 受注日（売上日）の税率を、税率表から引く。
   * @param category - 税区分の値（1=標準、2=軽減）。
   * @returns 税率（0.1 など）。受注日が空、または表にないときは 0。
   */
  function taxRateOf(category: number): number {
    const date = String($form.find(".js-order-date").val() || "");
    let entry = null as TaxRateEntry | null;
    taxRates.forEach(function (e) {
      if (e.from <= date) {
        entry = e;
      }
    });
    if (!entry) {
      return 0;
    }
    return Number(category) === 2 ? Number(entry.reduced || 0) : Number(entry.standard);
  }

  /**
   * @param $row - 明細の行。
   * @returns 品名を入力する行（商品を選ばない区分）なら true。
   */
  function isFreeRow($row: JQuery): boolean {
    return String($row.find(".js-category option:selected").data("free")) === "1";
  }

  /**
   * @param $row - 明細の行。
   * @returns 行の税区分の値。品名の行は選んだ税区分、商品の行は商品の税区分（商品を選んでいなければ NaN）。
   */
  function categoryOf($row: JQuery): number {
    return isFreeRow($row) ? Number($row.find("select[name$='.TaxCategory']").val()) : Number($row.find(".js-tax").data("category"));
  }

  /**
   * @param $row - 明細の行。
   * @returns 輸出免税になる行か。品名の行は税区分が輸出免税、商品の行は輸出免税の取引の課税商品。
   */
  function isExportRow($row: JQuery): boolean {
    if (isFreeRow($row)) {
      return $row.find("select[name$='.TaxCategory']").val() === TaxCategory.ExportExempt;
    }
    return isExportTrade() && String($row.find(".js-tax").data("taxable")) === "true";
  }

  /**
   * @param $row - 明細の行。
   * @returns 単価を税込（内税）にできる行か。消費税調整の行、輸出免税の取引の商品の行、税区分が標準・軽減でない品名の行は、できない。
   */
  function canBeInclusive($row: JQuery): boolean {
    if (String($row.find(".js-category option:selected").data("behavior")) === LineBehavior.TaxAdjust) {
      return false;
    }
    if (isFreeRow($row)) {
      const category = $row.find("select[name$='.TaxCategory']").val();
      return category === TaxCategory.Standard || category === TaxCategory.Reduced;
    }
    return String($row.find(".js-tax").data("taxable")) === "true" && !isExportTrade();
  }

  /**
   * @param $row - 明細の行。
   * @returns 単価の欄の値。
   */
  function readPrice($row: JQuery): number {
    return window.MoneyInput.toNumber($row.find("input[name$='.UnitPrice']").val() as string);
  }

  /**
   * 単価の欄に値を入れる。
   * @param $row - 明細の行。
   * @param value - 単価。
   */
  function writePrice($row: JQuery, value: number): void {
    $row.find("input[name$='.UnitPrice']").val(value).trigger("money:format");
  }

  /**
   * 税込の単価を、受注日の税率で税抜にする（単価 ÷ (1 ＋ 税率) を小数第3位に四捨五入）。画面の初期値で、直せる。
   * 換算したことを行に覚えておく（輸出免税でなくなったとき、打ち直していなければ元に戻すため）。税率が引けなければ、そのまま返す。
   * @param $row - 明細の行。
   * @param price - 税込の単価。
   * @returns 行に入れる単価。
   */
  function toExclusive($row: JQuery, price: number): number {
    $row.removeData("preExportPrice").removeData("convertedTo");
    const rate = taxRateOf($row.data("basisCategory") as number);
    if (!(rate > 0)) {
      return price;
    }
    const converted = Math.round(price / (1 + rate) * 1000) / 1000;
    $row.data("preExportPrice", price).data("convertedTo", converted);
    return converted;
  }

  /**
   * マスタの単価を行に入れるときの換算。税込単価の商品が輸出免税の行になるなら税抜にし、それ以外はそのまま返す。
   * @param $row - 明細の行。
   * @param price - マスタの単価。
   * @returns 行に入れる単価。
   */
  function adjustForExport($row: JQuery, price: number): number {
    $row.removeData("preExportPrice").removeData("convertedTo");
    if ($row.find(".js-tax").data("inclusive") === true && isExportRow($row)) {
      $row.data("basisCategory", categoryOf($row));
      return toExclusive($row, price);
    }
    return price;
  }

  /**
   * 受注日が変わったとき、輸出免税のために換算した単価（打ち直していないもの）を、新しい税率で換算し直す。
   * @param $row - 明細の行。
   */
  function reconvert($row: JQuery): void {
    const converted = $row.data("convertedTo") as number | undefined;
    if (converted !== undefined && Math.abs(readPrice($row) - converted) < 0.0005) {
      writePrice($row, toExclusive($row, $row.data("preExportPrice") as number));
    }
  }

  /**
   * 「税込」チェックを、行の状態に合わせる。できない行は、チェックを外して無効にする（もとの値は覚えておき、できる行に戻ったら戻す）。
   * 税込で入れた単価が輸出免税の行になるときは、単価を税抜に換算する。できる行に戻ったとき、換算した単価を打ち直していなければ元に戻し、
   * 打ち直していれば、その単価は税抜として扱う（チェックは外したまま）。サーバーは、内税のまま送られた免税・非課税の行を断るので、送る値も false にする。
   * @param $row - 明細の行。
   */
  function syncInclusive($row: JQuery): void {
    const $box = $row.find(".js-inclusive");
    if (canBeInclusive($row)) {
      $row.data("basisCategory", categoryOf($row));
      if ($box.prop("disabled")) {
        $box.prop("disabled", false);
        let saved = $box.data("saved") === true;
        $box.removeData("saved");
        if ($row.data("convertedTo") !== undefined) {
          if (Math.abs(readPrice($row) - ($row.data("convertedTo") as number)) < 0.0005) {
            writePrice($row, $row.data("preExportPrice") as number);
          } else {
            saved = false;
          }
          $row.removeData("preExportPrice").removeData("convertedTo");
        }
        $box.prop("checked", saved);
      }
    } else if (!$box.prop("disabled")) {
      const wasChecked = $box.prop("checked") as boolean;
      $box.data("saved", wasChecked).prop({ checked: false, disabled: true });
      if (wasChecked && isExportRow($row)) {
        writePrice($row, toExclusive($row, readPrice($row)));
      }
    }
  }

  /**
   * 「税込」チェックに値を入れる（商品を選んだとき）。無効の行は、戻ったときに入る値として覚える。
   * @param $row - 明細の行。
   * @param value - 税込にするか。
   */
  function setInclusive($row: JQuery, value: boolean): void {
    const $box = $row.find(".js-inclusive");
    syncInclusive($row);
    if ($box.prop("disabled")) {
      $box.data("saved", value);
    } else {
      $box.prop("checked", value);
    }
  }

  /**
   * 品名を入力する行の税区分の初期値を、取引に合わせる（標準・軽減⇒輸出免税。取引を外したら、輸出免税にする前の値に戻す。
   * 不課税・非課税は触らない）。利用者が自分で選んだ行と、消費税調整の行（輸出免税は選べない）は変えない。
   * @param $row - 明細の行。
   */
  function defaultFreeTax($row: JQuery): void {
    const $select = $row.find("select[name$='.TaxCategory']");
    if ($select.data("manual") === true) {
      return;
    }
    const taxAdjust = String($row.find(".js-category option:selected").data("behavior")) === LineBehavior.TaxAdjust;
    if (isExportTrade() && !taxAdjust && ($select.val() === TaxCategory.Standard || $select.val() === TaxCategory.Reduced)) {
      $select.data("before", $select.val() as string).val(TaxCategory.ExportExempt);
    } else if ((!isExportTrade() || taxAdjust) && $select.val() === TaxCategory.ExportExempt) {
      $select.val(($select.data("before") as string | undefined) || TaxCategory.Standard).removeData("before");
    }
  }

  // 利用者が品名を入力する行の税区分を選んだら、取引を切り替えても、その値は変えない。
  $body.on("change", "select[name$='.TaxCategory']", function (event) {
    const $select = $(event.currentTarget as HTMLElement);
    $select.data("manual", true);
    syncInclusive($select.closest("tr"));
  });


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
   * 明細行を1行追加して、コード欄にカーソルを移す。
   */
  function addLine(): void {
    const index = $body.children("tr").length;
    const html = $("#lineTemplate").html().replace(/__index__/g, String(index));
    $body.append($.parseHTML(html.trim()));
    defaultFreeTax($body.children("tr").last());
    syncInclusive($body.children("tr").last());
    reindex();
    reparseValidation();
    $body.children("tr").last().find(".js-lookup-code").trigger("focus");
  }

  /**
   * 入力中の内容をサーバーに送り、合計欄を描き直す。
   */
  function preview(): void {
    if (previewRequest) {
      previewRequest.abort();
    }
    // フォーム全体（偽造防止トークンを含む）を送り、合計欄の HTML を受け取る。
    previewRequest = $.post($form.data("previewUrl") as string, $form.serialize())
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
  function schedulePreview(): void {
    clearTimeout(previewTimer);
    previewTimer = setTimeout(preview, 300);
  }

  $("#addLine").on("click", addLine);

  // 何も入力していない行は、登録の前に取り除く（1行は残す）。入力途中の行はそのままエラーにする。
  $form.on("click", "[type='submit']", function () {
    let removed = false;
    $body.children("tr").each(function () {
      const $row = $(this);
      const blank = $row.find(".js-lookup-code, input[name$='.ProductName'], input[name$='.Quantity'], input[name$='.UnitPrice']")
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

  /**
   * 納入先の入力状況に合わせて、Enter で飛ばす欄を切り替える。
   * 納入先：マスタを選んだら名称や住所を入れる。得意先を変えたら入れ直す。
   * Enter 移動では、入力の要らない欄を飛ばす（data-enter-skip）。
   */
  function updateDeliverySkip(): void {
    const selected = $form.find("[name='DeliveryDestinationId']").val() !== "";
    const named = String($form.find("[name='DeliveryName']").val() || "").trim() !== "";
    $form.find("[name='DeliveryName']").attr("data-enter-skip", selected ? "" : null);
    $form.find(".js-delivery-detail").attr("data-enter-skip", selected || !named ? "" : null);
  }

  /**
   * 納入先の名称・郵便番号・住所・電話を入れる。
   * @param {{name: string, postalCode: string, address: string, phone: string}|null} item 選んだ納入先。null なら空にする。
   */
  function fillDelivery(item: DestinationItem | null): void {
    $form.find("[name='DeliveryName']").val(item ? item.name : "");
    $form.find("[name='DeliveryPostalCode']").val(item ? item.postalCode : "");
    $form.find("[name='DeliveryAddress']").val(item ? item.address : "");
    $form.find("[name='DeliveryPhone']").val(item ? item.phone : "");
    updateDeliverySkip();
  }

  // 納入先を選んだら内容を入れ、解除したら消す。
  $form.on("lookup:selected", ".js-destination", function (_event, item: DestinationItem) {
    fillDelivery(item);
  });
  $form.on("lookup:cleared", ".js-destination", function () {
    fillDelivery(null);
  });
  $form.on("input", ".js-delivery", updateDeliverySkip);
  // 得意先が変わったら、前の得意先の納入先を消す。
  $form.on("lookup:selected lookup:cleared", ".js-customer", function () {
    const $destination = $form.find(".js-destination");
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

  // 行を削除して、添字・入力チェック・合計を直す。
  $body.on("click", ".js-remove-line", function (event) {
    $(event.currentTarget as HTMLElement).closest("tr").remove();
    reindex();
    reparseValidation();
    schedulePreview();
  });

  /**
   * 調整の行（金額調整・消費税調整）は、金額だけを入力する。数量と単価は固定し、Enter では飛ばす。
   * @param $row - 明細の行。
   */
  function applyAdjustment($row: JQuery): void {
    const behavior = String($row.find(".js-category option:selected").data("behavior"));
    const adjustment = behavior === LineBehavior.AmountAdjust || behavior === LineBehavior.TaxAdjust;
    const $fixed = $row.find("input[name$='.Quantity'], input[name$='.UnitPrice']");
    const $amount = $row.find("input[name$='.Amount']");
    const wasAdjustment = $row.data("adjustment") === true;
    $row.data("adjustment", adjustment);
    $row.find(".js-adjust-part").toggleClass("d-none", !adjustment);
    // 返品の行だけ、在庫に戻すか廃棄するかを選べる（直接売上の画面だけにある選択）。
    $row.find(".js-return-part").toggleClass("d-none", behavior !== LineBehavior.Return);
    $fixed.prop("readonly", adjustment).toggleClass("bg-body-secondary", adjustment).attr("data-enter-skip", adjustment ? "" : null);
    $row.find("input[name$='.Unit']").prop("readonly", adjustment).toggleClass("bg-body-secondary", adjustment);
    $amount.attr("data-enter-skip", adjustment ? null : "")
      .attr("placeholder", behavior === LineBehavior.TaxAdjust ? "±消費税" : adjustment ? "±金額" : "自動");
    if (adjustment) {
      $row.find("input[name$='.Quantity']").val(1);
      $row.find("input[name$='.UnitPrice']").val(0);
    } else if (wasAdjustment) {
      $row.find("input[name$='.UnitPrice'], input[name$='.RelatedSlipNumber']").val("");
      $amount.val("");
    }
  }

  // 区分によって、商品を選ぶ行と品名を入力する行を切り替える。
  $body.on("change", ".js-category", function (event) {
    const $category = $(event.currentTarget as HTMLElement);
    const $row = $category.closest("tr");
    const $option = $category.find("option:selected");
    const free = String($option.data("free")) === "1";
    $row.find(".js-product-part").toggleClass("d-none", free);
    $row.find(".js-free-part").toggleClass("d-none", !free);
    // 返品の行は、販売をやめた（無効な）商品も検索できる。
    $row.find(".js-lookup.js-product-part").attr("data-include-inactive", String($option.data("behavior")) === LineBehavior.Return ? "" : null);
    // 品名の初期値は区分名。打ち直した品名は残す。
    const $name = $row.find("input[name$='.ProductName']");
    const isDefault = !$name.val() || $category.find("option").filter(function () { return $(this).data("name") === $name.val(); }).length > 0;
    if (isDefault) {
      $name.val(free ? $option.data("name") as string : "");
    }
    if (free) {
      if ($row.data("productId")) {
        // 商品の行から品名の行に替えたら、前の商品の税込・税区分の設定を引き継がない（品名の行の基準は、初期値が税抜）。
        $row.find(".js-tax").data("taxable", false).data("inclusive", false).data("category", 0).text("");
        $row.removeData("productId").removeData("preExportPrice").removeData("convertedTo");
        setInclusive($row, false);
      }
      defaultFreeTax($row);
      const $lookup = $row.find(".js-lookup");
      $lookup.find(".js-lookup-id").val("");
      $lookup.find(".js-lookup-code").val("").removeData("resolved");
      $lookup.find(".js-lookup-name").text("").removeAttr("title");
      fillUnits($row, []);
      $row.find(".js-conversion").val("").addClass("d-none");
      const $quantity = $row.find("input[name$='.Quantity']");
      if (!$quantity.val()) {
        $quantity.val(1);
      }
    }
    // サンプルは無償。
    if (String($option.data("behavior")) === LineBehavior.Sample) {
      $row.find("input[name$='.UnitPrice']").val(0);
    }
    applyAdjustment($row);
    syncUnit($row);
    syncInclusive($row);
    schedulePreview();
  });

  /**
   * 商品の行：単位の選択肢を作り直す。先頭は基準単位。最初に選ぶのは、主要単位（なければ基準単位）。
   * @param $row - 明細の行。
   * @param {Array<{name: string, conversionQuantity: number, unitPrice: number}>} units 単位の一覧。空なら選択肢を消す。
   * @param primaryUnit - 主要単位の名称（なければ基準単位）。
   */
  function fillUnits($row: JQuery, units: ProductUnit[] | undefined, primaryUnit?: string | null): void {
    const $select = $row.find(".js-unit-select").empty();
    const list = units || [];
    const chosen = Math.max(0, list.findIndex(function (unit) { return unit.name === primaryUnit; }));
    list.forEach(function (unit, index) {
      $("<option>", { value: unit.name, text: unit.name })
        .attr("data-conversion", unit.conversionQuantity).attr("data-price", unit.unitPrice)
        .prop("selected", index === chosen).appendTo($select);
    });
  }

  /**
   * @param $row - 明細の行。
   * @returns サンプル（無償）の区分なら true。
   */
  function isSample($row: JQuery): boolean {
    return String($row.find(".js-category option:selected").data("behavior")) === LineBehavior.Sample;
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
    $conversion.toggleClass("d-none", !many || $row.find(".js-product-part").first().hasClass("d-none"));
    $conversion.val($option.length ? $option.attr("data-conversion") ?? "" : "")
      .prop("readonly", isBase).toggleClass("bg-body-secondary", isBase);
    if ($option.length) {
      writePrice($row, isSample($row) ? 0 : adjustForExport($row, Number($option.attr("data-price"))));
    }
  }

  /**
   * 画面を開いたとき、品名入力に切り替えたときの、換算数量の欄の表示と固定（値は変えない）。
   * @param $row - 明細の行。
   */
  function syncUnit($row: JQuery): void {
    const $select = $row.find(".js-unit-select");
    const many = $select.find("option").length > 1;
    const isBase = $select.find("option:selected").index() <= 0;
    const free = $row.find(".js-lookup").hasClass("d-none");
    $row.find(".js-conversion").toggleClass("d-none", !many || free)
      .prop("readonly", isBase).toggleClass("bg-body-secondary", isBase);
  }

  // 商品を選んだら、単位・税率・標準単価を反映する。
  $body.on("lookup:selected", ".js-lookup", function (event, product: ProductItem) {
    const $row = $(event.currentTarget as HTMLElement).closest("tr");
    $row.find(".js-tax").data("label", product.taxLabel).data("taxable", product.isTaxable === true)
      .data("inclusive", product.isTaxInclusive === true).data("category", product.taxCategory);
    $row.data("basisCategory", product.taxCategory);
    showTax($row);
    // 同じ商品を選び直しただけ（変更画面で Enter を押したなど）なら、選んだ単位・換算数量・単価はそのまま。
    if ($row.data("productId") === String(product.id)) {
      return;
    }
    $row.data("productId", String(product.id));
    setInclusive($row, product.isTaxInclusive === true);
    fillUnits($row, product.units || [{ name: product.unit, conversionQuantity: 1, unitPrice: product.unitPrice }], product.primaryUnit);
    applyUnit($row);
    schedulePreview();
  });

  // 商品の選択を解除したら、税率・単位・換算数量を消す。
  $body.on("lookup:cleared", ".js-lookup", function (event) {
    const $row = $(event.currentTarget as HTMLElement).closest("tr");
    $row.find(".js-tax").data("label", "").data("taxable", false).data("inclusive", false).data("category", 0).text("");
    $row.removeData("productId").removeData("preExportPrice").removeData("convertedTo");
    setInclusive($row, false);
    fillUnits($row, []);
    $row.find(".js-conversion").val("").addClass("d-none");
    schedulePreview();
  });

  // 単位を変えると、換算数量と単価が連動する。
  $body.on("change", ".js-unit-select", function (event) {
    applyUnit($(event.currentTarget as HTMLElement).closest("tr"));
    schedulePreview();
  });

  // 換算数量を直したら、選んだ単位の基準単位あたりの単価で、単価を計算し直す。
  $body.on("input", ".js-conversion", function (event) {
    const input = event.currentTarget as HTMLInputElement;
    const $row = $(input).closest("tr");
    const $option = $row.find(".js-unit-select option:selected");
    const conversion = Number(input.value);
    const price = Number($option.attr("data-price"));
    const baseConversion = Number($option.attr("data-conversion"));
    if (conversion > 0 && price >= 0 && baseConversion > 0 && !isSample($row)) {
      // 単価の計算はサーバーで行う（画面に計算式を持たない）。
      $.getJSON($form.data("priceUrl") as string, { price: price, conversion: baseConversion, newConversion: conversion })
        .done(function (value: number | string) {
          // 応答を待つ間に、換算数量がさらに変わっていたら、使わない。
          if (Number($row.find(".js-conversion").val()) === conversion) {
            writePrice($row, adjustForExport($row, Number(value)));
            schedulePreview();
          }
        });
    }
  });

  // 金額を打ったら合計を計算し直す。
  $body.on("input", ".js-amount", schedulePreview);
  $body.children("tr").each(function () {
    // 画面を開いた時点の商品を覚えておく（同じ商品の選び直しと、別の商品への変更を見分ける）。
    $(this).data("productId", $(this).find(".js-product-part .js-lookup-id").val() || "");
    applyAdjustment($(this));
    syncUnit($(this));
  });
  // 画面を開いた時点の税の表示（サーバーが出した表示を、取引に合わせて直す）。
  $body.find(".js-tax").each(function () {
    $(this).data("label", $(this).text().trim());
  });
  $body.children("tr").each(function () {
    showTax($(this));
    syncInclusive($(this));
  });

  // 得意先を選んだら、その得意先の「輸出免税の取引」を初期値にする（同じ得意先を選び直しただけなら、変えない）。
  let exportCustomerId = String($form.find("[name='CustomerId']").val() || "");
  $form.on("lookup:selected", ".js-customer", function (_event, customer: CustomerItem) {
    if (String(customer.id) !== exportCustomerId) {
      exportCustomerId = String(customer.id);
      // チェックの値が実際に変わるときだけ、取引の切り替えとして扱う（変わらないなら、利用者が選んだ税区分も、そのまま）。
      if ((customer.isExportTrade === true) !== isExportTrade()) {
        $exportTrade.prop("checked", customer.isExportTrade === true).trigger("change");
      }
    }
  });

  // 取引を切り替えたら、商品の行の税の表示と、品名を入力する行の税区分の初期値を合わせる。
  $exportTrade.on("change", function () {
    $body.children("tr").each(function () {
      const $row = $(this);
      showTax($row);
      defaultFreeTax($row);
      // 税込の単価は、輸出免税の行になると税抜に換算され、免税でなくなると元に戻る（syncInclusive）。入数・単位には触らない。
      syncInclusive($row);
    });
    schedulePreview();
  });

  // 受注日（税率）と得意先（計算単位・丸め方）が変わると、合計も変わる。
  $form.on("change", ".js-order-date", function () {
    $body.children("tr").each(function () {
      reconvert($(this));
    });
    schedulePreview();
  });
  // 「税込」を切り替えたら、合計も変わる。
  $body.on("change", ".js-inclusive", schedulePreview);
  $form.on("lookup:selected lookup:cleared", ".js-customer", schedulePreview);
  $form.on("change", ".js-tax-adjust", schedulePreview);

  reindex();
})(jQuery);
