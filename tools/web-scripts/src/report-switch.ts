// 帳票の画面で表示する会社を切り替える。
// 条件欄に入力して「表示」を押す前でも、今の入力値を引き継いで切り替える。
(function () {
  "use strict";

  const select = document.getElementById("showCustomer") as HTMLSelectElement | null;
  const conditions = document.getElementById("ledgerConditions") as HTMLFormElement | null;
  const NAMES = ["from", "to", "unit", "staffCode", "customerCodeFrom", "customerCodeTo"];

  /**
   * 条件欄の、今の入力値を集める。
   * @returns 条件の名前と値。空の欄は含めない。
   */
  function currentConditions(): Record<string, string> {
    const values: Record<string, string> = {};
    if (!conditions) {
      return values;
    }
    NAMES.forEach(function (name) {
      const field = conditions.elements.namedItem(name) as HTMLInputElement | null;
      if (field && field.value) {
        values[name] = field.value;
      }
    });
    return values;
  }

  document.querySelectorAll<HTMLAnchorElement>(".js-ledger-show").forEach(function (link) {
    // 前の会社・次の会社のリンクは、条件欄の今の値で開く（別のタブで開く操作は、そのまま通す）。
    link.addEventListener("click", function (event) {
      if (!conditions || event.button !== 0 || event.ctrlKey || event.metaKey || event.shiftKey) {
        return;
      }
      event.preventDefault();
      const params = new URLSearchParams(currentConditions());
      params.set("show", link.dataset["show"] ?? "");
      window.location.href = conditions.action + "?" + params.toString();
    });
  });

  if (select) {
    // 選んだ会社の帳票を、条件欄の今の値で読み直す。
    select.addEventListener("change", function () {
      const values = currentConditions();
      const form = select.form!;
      form.querySelectorAll<HTMLInputElement>("input[type=hidden]").forEach(function (input) {
        input.value = values[input.name] || "";
      });
      form.submit();
    });
  }
})();
