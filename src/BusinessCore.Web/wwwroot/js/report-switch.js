// 帳票の画面で表示する会社を選んだら、すぐ切り替える。
(function () {
  "use strict";

  var select = document.getElementById("showCustomer");

  if (select) {
    // 選んだ会社の帳票を読み直す。
    select.addEventListener("change", function () {
      select.form.submit();
    });
  }
})();
