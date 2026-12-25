// 全画面共通の処理。画面ごとの処理は別のファイル（wwwroot/js/）に書く。
(function ($) {
  "use strict";

  // jQuery Validation の既定メッセージを日本語にする。
  // （項目ごとのメッセージはサーバーの属性から data-val-* で渡るので、ここは予備）
  if ($.validator) {
    $.extend($.validator.messages, {
      required: "入力してください。",
      number: "数値を入力してください。",
      date: "正しい日付を入力してください。",
      email: "メールアドレスの形式が正しくありません。",
      maxlength: $.validator.format("{0}文字以内で入力してください。"),
      min: $.validator.format("{0}以上の値を入力してください。"),
      max: $.validator.format("{0}以下の値を入力してください。"),
      step: $.validator.format("{0}の単位で入力してください。")
    });
  }

  // 二重送信の防止：POST するフォームは、送信が始まったら 2回目以降を止める。
  // 画面固有の処理や入力チェックが送信を取り消した場合は何もしない。
  $(document).on("submit", "form[method='post']", function (event) {
    const $form = $(this);
    if (event.isDefaultPrevented()) {
      return;
    }
    if ($form.data("submitting")) {
      event.preventDefault();
      return;
    }
    $form.data("submitting", true);
    $form.find("[type='submit']").addClass("disabled");
  });

  // 「戻る」で画面がキャッシュから復元されたときは、送信中の状態を解除する。
  $(window).on("pageshow", function () {
    $("form[method='post']").removeData("submitting").find("[type='submit']").removeClass("disabled");
  });

  /**
   * 消費税の計算単位が明細単位のとき、注意を表示する。
   * 消費税の計算単位が明細単位（指定なしで会社が明細単位の場合を含む）のとき、注意を表示する。
   */
  function toggleTaxUnitWarning(): void {
    $<HTMLSelectElement>(".js-tax-unit").each(function () {
      const unit = this.value || this.dataset["companyUnit"];
      $("#taxUnitWarning").toggleClass("d-none", unit !== "3");
    });
  }

  $(document).on("change", ".js-tax-unit", toggleTaxUnitWarning);
  toggleTaxUnitWarning();

  // 確認ダイアログ：data-confirm="メッセージ" を持つボタンは、モーダルで確認してから送信する。
  let pendingButton: HTMLElement | null = null;

  // 確認が済んでいなければ、送信を止めてモーダルを出す。
  $(document).on("click", "button[data-confirm]", function (event) {
    const button = event.currentTarget as HTMLButtonElement;
    if (button.dataset.confirmed === "true") {
      delete button.dataset.confirmed;
      return;
    }
    event.preventDefault();
    pendingButton = button;
    $("#confirmModalMessage").text(button.dataset["confirm"] ?? "");
    bootstrap.Modal.getOrCreateInstance(document.getElementById("confirmModal")!).show();
  });

  // モーダルで OK を押したら、元のボタンを押し直す。
  $(document).on("click", "#confirmModalOk", function () {
    bootstrap.Modal.getOrCreateInstance(document.getElementById("confirmModal")!).hide();
    if (pendingButton) {
      pendingButton.dataset.confirmed = "true";
      pendingButton.click();
      pendingButton = null;
    }
  });
})(jQuery);
