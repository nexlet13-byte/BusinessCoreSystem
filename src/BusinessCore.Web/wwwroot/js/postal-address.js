// 郵便番号から住所を引く。<input data-postal-target="住所欄のセレクター"> に適用する。
// 住所欄が空か、前に自動で入れたままなら上書きする。手で入力した住所は、「住所検索」ボタンを押したときだけ置き換える。
(function ($) {
  "use strict";

  var url = $("script[data-address-url]").data("addressUrl");

  function search($postal, force) {
    var digits = ($postal.val() || "").normalize("NFKC").replace(/\D/g, "");
    var $address = $($postal.data("postalTarget"));
    var $message = $postal.closest("[data-postal-field]").find(".js-postal-message");
    $message.text("");
    if (digits.length !== 7) {
      if (force) {
        $message.text("郵便番号は7桁で入力してください。");
      }
      return;
    }
    $postal.val(digits.slice(0, 3) + "-" + digits.slice(3));

    $.getJSON(url, { postalCode: digits })
      .done(function (result) {
        var current = $address.val();
        if (force || !current || current === $address.data("autoAddress")) {
          $address.val(result.address).data("autoAddress", result.address).trigger("input");
        }
      })
      .fail(function (xhr) {
        $message.text(xhr.status === 404 ? "該当する住所がありません。" : "住所を取得できませんでした。");
      });
  }

  $("input[data-postal-target]").each(function () {
    var $postal = $(this);
    $postal.wrap($("<div>", { "class": "input-group flex-nowrap" }));
    var $button = $("<button>", { type: "button", "class": "btn btn-outline-secondary text-nowrap", tabindex: -1, text: "住所検索" });
    $button.insertAfter($postal).on("click", function () { search($postal, true); });
    $postal.parent().parent().attr("data-postal-field", "");
    $("<div>", { "class": "text-danger small js-postal-message" }).insertAfter($postal.parent());
  });

  $(document).on("change", "input[data-postal-target]", function () {
    search($(this), false);
  });
})(jQuery);
