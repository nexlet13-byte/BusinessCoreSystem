// 入金の入力画面：明細行の追加・削除、合計の表示、税区分・振込先の口座・売掛金の発生日の欄の表示切り替え。
(function ($) {
  "use strict";

  const $form = $("#receiptForm");
  const $body = $("#receiptLines tbody");
  const maxLines = Number($form.data("maxLines"));
  // 税区分の初期値。輸出免税の取引の得意先なら「輸出免税」（3）、そうでなければ「標準税率」（1）。
  // 請求先が入った状態で開いたとき（未消込の入金の確定、入力エラーでの出し直し）は、サーバーが渡した値から始める。
  let defaultTax = String($form.data("exportTrade")) === "true" ? "3" : "1";

  /**
   * 行の追加・削除で、name・id の添字を 0 から振り直す。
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
   * 明細の金額の合計を表示する。
   */
  function total(): void {
    const sum = $body.find<HTMLInputElement>(".js-amount").toArray().reduce(function (acc, input) {
      return acc + window.MoneyInput.toNumber(input.value);
    }, 0);
    $("[data-total=receipt]").text(sum.toLocaleString("ja-JP") + " 円");
  }

  // 行を追加して、区分のコード欄にカーソルを移す。
  $("#addLine").on("click", function () {
    const index = $body.children("tr").length;
    $body.append($.parseHTML($("#lineTemplate").html().replace(/__index__/g, String(index)).trim()));
    $body.children("tr").last().find(".js-tax-select").val(defaultTax);
    reindex();
    applyCategory($body.children("tr").last(), false);
    $body.children("tr").last().find(".js-category-code").trigger("focus").trigger("select");
  });

  // 行を削除して、添字と合計を直す。
  $body.on("click", ".js-remove-line", function (event) {
    $(event.currentTarget as HTMLElement).closest("tr").remove();
    reindex();
    total();
  });

  /**
   * 区分に合わせて、税区分・振込先の口座・相殺の仕入先・売掛金の発生日の欄の表示を切り替える。
   * 課税の区分のときだけ税区分の欄を、振込のときだけ口座の欄を、相殺のときだけ仕入先の欄を、貸倒れのときだけ発生日の欄を表示する。
   * @param $row - 明細行（tr）。
   * @param clear - 振込・相殺・貸倒れ以外のとき、口座・仕入先・発生日の値を空にするか。
   */
  function applyCategory($row: JQuery, clear: boolean): void {
    const $option = $row.find(".js-category option:selected");
    const taxed = String($option.data("taxed")) === "1";
    const badDebt = String($option.data("baddebt")) === "1";
    const transfer = String($option.data("transfer")) === "1";
    const offset = String($option.data("offset")) === "1";
    $row.find(".js-tax-select").toggleClass("invisible", !taxed);
    // 隠れている間は、Enter で飛ばす（最終行の最後の項目で Enter を押すと、行が増えるように）。
    const $occurredOn = $row.find(".js-occurred-on").toggleClass("invisible", !badDebt).attr("data-enter-skip", badDebt ? null : "");
    if (!badDebt && clear) {
      $occurredOn.val("");
    }
    // 口座も同じ。隠れている間は Enter で飛ばし、振込以外に変えたら選んだ口座を消す。
    const $bankAccount = $row.find(".js-bank-account").toggleClass("invisible", !transfer).attr("data-enter-skip", transfer ? null : "");
    if (!transfer && clear) {
      $bankAccount.val("");
    }
    // 相殺の仕入先も同じ。
    // 虫眼鏡の欄なので、欄全体を隠し、コード欄を Enter の移動から外す。選んだ仕入先は Id・コード・名称とも消す。
    const $supplier = $row.find(".js-supplier").toggleClass("invisible", !offset);
    $supplier.find(".js-lookup-code").attr("data-enter-skip", offset ? null : "");
    if (!offset && clear) {
      $supplier.find(".js-lookup-id, .js-lookup-code").val("");
      $supplier.find(".js-lookup-name").text("").removeAttr("title");
      $supplier.find(".js-lookup-message").addClass("d-none").text("");
    }
  }

  // 区分を変えたら欄の表示を切り替える（貸倒れ以外に変えたら、発生日は空にする）。
  $body.on("change", ".js-category", function (event) {
    applyCategory($(event.currentTarget as HTMLElement).closest("tr"), true);
  });

  // 得意先を選んだら、税区分の初期値を得意先に合わせる。まだ前の初期値のままの行だけ変える（選び直した値は残す）。
  function applyDefaultTax(next: string): void {
    if (next !== defaultTax) {
      $body.find<HTMLSelectElement>(".js-tax-select").filter(function () {
        return this.value === defaultTax && $(this).data("manual") !== true;
      }).val(next);
      defaultTax = next;
    }
  }
  $form.on("lookup:selected", ".js-customer", function (_event, customer: { isExportTrade?: boolean }) {
    applyDefaultTax(customer.isExportTrade === true ? "3" : "1");
  });
  $form.on("lookup:cleared", ".js-customer", function () {
    applyDefaultTax("1");
  });
  // 利用者が選んだ税区分は、請求先を替えても変えない。
  $body.on("change", ".js-tax-select", function (event) {
    $(event.currentTarget as HTMLElement).data("manual", true);
  });

  $body.on("input", ".js-amount", total);

  reindex();
  // 再表示された行も、区分に合わせて欄の表示を整える（値は消さない）。
  $body.children("tr").each(function (_index, row) {
    applyCategory($(row), false);
  });
  total();
  $form.find(".js-customer .js-lookup-code").trigger("focus");
})(jQuery);
