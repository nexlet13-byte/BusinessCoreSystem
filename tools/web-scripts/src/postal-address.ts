// 郵便番号から住所を引く。<input data-postal-target="住所欄のセレクター"> に適用する。
// 住所欄が空か、前に自動で入れたままなら上書きする。手で入力した住所は、「住所検索」ボタンを押したときだけ置き換える。
(function ($) {
  "use strict";

  /** 住所検索の API（/api/postal-codes/...）の応答。 */
  interface AddressResult {
    address: string;
  }

  const url = $("script[data-address-url]").data("addressUrl") as string;

  /**
   * 郵便番号から住所を引いて、住所欄に入れる。
   * @param $postal - 郵便番号の入力欄。
   * @param force - 手で入力した住所も置き換えるなら true（ボタンを押したとき）。
   */
  function search($postal: JQuery, force: boolean): void {
    const digits = String($postal.val() || "").normalize("NFKC").replace(/\D/g, "");
    const $address = $($postal.data("postalTarget") as string);
    const $message = $postal.closest("[data-postal-field]").find(".js-postal-message");
    $message.text("");
    if (digits.length !== 7) {
      if (force) {
        $message.text("郵便番号は7桁で入力してください。");
      }
      return;
    }
    $postal.val(digits.slice(0, 3) + "-" + digits.slice(3));

    $.getJSON(url, { postalCode: digits })
      .done(function (result: AddressResult) {
        const current = $address.val();
        if (force || !current || current === $address.data("autoAddress")) {
          $address.val(result.address).data("autoAddress", result.address).trigger("input");
        }
      })
      .fail(function (xhr) {
        $message.text(xhr.status === 404 ? "該当する住所がありません。" : "住所を取得できませんでした。");
      });
  }

  // 郵便番号の欄に「住所検索」ボタンとメッセージ欄を付ける。
  $("input[data-postal-target]").each(function () {
    const $postal = $(this);
    $postal.wrap($("<div>", { "class": "input-group flex-nowrap" }));
    const $button = $("<button>", { type: "button", "class": "btn btn-outline-secondary text-nowrap", tabindex: -1, text: "住所検索" });
    $button.insertAfter($postal).on("click", function () { search($postal, true); });
    $postal.parent().parent().attr("data-postal-field", "");
    $("<div>", { "class": "text-danger small js-postal-message" }).insertAfter($postal.parent());
  });

  // 郵便番号を入力したら、自動で住所を引く。
  $(document).on("change", "input[data-postal-target]", function (event) {
    search($(event.currentTarget as HTMLElement), false);
  });
})(jQuery);
