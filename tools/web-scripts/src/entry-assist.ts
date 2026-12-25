// 伝票入力の補助（全画面で読み込む）。
// 1. 区分のコード入力：<select class="js-category"> の隣の .js-category-code にコードを打つと選択する。
// 2. 取引状況：<div id="customerBalance" data-url> に、選んだ得意先の売掛残高などを表示する。
// 3. 入金予定日の見込み：<div id="dueDateForecast" data-url> に、得意先と各日付から見込みを表示する（出荷・直接売上）。
(function ($) {
  "use strict";

  /**
   * コードを比較用に整える（全角を半角に、前後の空白を除き、大文字にする）。
   * @param code - 入力されたコード。
   * @returns 整えたコード。
   */
  function normalize(code: string): string {
    return (code || "").normalize("NFKC").trim().toUpperCase();
  }

  /**
   * 区分の選択肢から、コードが一致するものを探す。
   * "7" でも "07" に一致させる。
   * @param $select - 区分の select。
   * @param code - 入力されたコード。
   * @returns 一致した option（なければ空）。
   */
  function findOption($select: JQuery, code: string): JQuery {
    const key = normalize(code).replace(/^0+(?=.)/, "");
    return $select.find("option").filter(function () {
      return String($(this).data("code")).toUpperCase().replace(/^0+(?=.)/, "") === key;
    }).first();
  }

  /**
   * 選択中の区分のコードを、隣の入力欄に表示する。
   * @param $select - 区分の select。
   */
  function showCode($select: JQuery): void {
    $select.closest(".input-group").find(".js-category-code").val($select.find("option:selected").data("code") as string);
  }

  // 区分のコードを打ったら、select を選び直す。
  $(document).on("change", ".js-category-code", function (event) {
    const input = event.currentTarget as HTMLInputElement;
    const $select = $(input).closest(".input-group").find("select.js-category");
    const $option = findOption($select, input.value);
    if ($option.length && !$option.prop("selected")) {
      $select.val($option.val() as string).trigger("change");
    }
    showCode($select); // 該当がなければ、元の区分のコードに戻す
  });

  // select で区分を選んだら、コード欄を合わせる。
  $(document).on("change", "select.js-category", function (event) {
    showCode($(event.currentTarget as HTMLElement));
  });

  const $balance = $("#customerBalance");

  /**
   * 得意先の取引状況を読み込んで表示する。
   * @param customerId - 得意先の Id。空なら表示を消す。
   */
  function loadBalance(customerId: number | string | null | undefined): void {
    if (!customerId) {
      $balance.empty();
      return;
    }
    $.get($balance.data("url") as string, { customerId: customerId })
      .done(function (html: string) { $balance.html(html); })
      .fail(function () { $balance.empty(); });
  }

  const $due = $("#dueDateForecast");
  let dueRequest = 0;

  /**
   * 入力中の得意先と日付から、入金予定日の見込みを読み込んで表示する。
   * 古い応答が新しい入力の結果を上書きしないよう、最後の要求の結果だけを使う。
   */
  function loadDueForecast(): void {
    const customerId = ($(".js-customer .js-lookup-id").val() || $due.data("customerId")) as string | number | undefined;
    // 直接売上かどうか（出荷は計上基準で計上日が決まるので、サーバーで見込みの求め方を分ける）。
    const params: Record<string, unknown> = { customerId: customerId, direct: $due.data("direct") === true };
    ["ShipmentDate", "DeliveryDate", "IssueDate", "SalesDate", "BillingDate"].forEach(function (name) {
      const value = $("[name=" + name + "]").val();
      if (value) {
        params[name.charAt(0).toLowerCase() + name.slice(1)] = value;
      }
    });
    const current = ++dueRequest;
    if (!customerId) {
      $due.empty();
      return;
    }
    $.get($due.data("url") as string, params)
      .done(function (html: string) { if (current === dueRequest) { $due.html(html); } })
      .fail(function () { if (current === dueRequest) { $due.empty(); } });
  }

  if ($due.length) {
    // 得意先を選び直したら、見込みも求め直す。
    $(document).on("lookup:selected", ".js-customer", function () { loadDueForecast(); });
    $(document).on("lookup:cleared", ".js-customer", function () { loadDueForecast(); });
    // 日付を変えたら、見込みを求め直す。
    $(document).on("change", "[name=ShipmentDate], [name=DeliveryDate], [name=IssueDate], [name=SalesDate], [name=BillingDate]", loadDueForecast);
    // 画面を開いた時点で得意先が決まっている場合。
    loadDueForecast();
  }

  if ($balance.length) {
    $(document).on("lookup:selected", ".js-customer", function (_event, item: { id: number | string }) { loadBalance(item.id); });
    $(document).on("lookup:cleared", ".js-customer", function () { loadBalance(null); });
    // 画面を開いた時点で得意先が決まっている場合。
    loadBalance(($balance.data("customerId") || $(".js-customer .js-lookup-id").val()) as string | number | undefined);
  }
})(jQuery);
