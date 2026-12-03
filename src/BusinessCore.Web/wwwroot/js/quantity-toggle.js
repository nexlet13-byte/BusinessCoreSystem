// 数量の表示を、伝票の単位（1ケース14本）と基準単位（38本）で切り替える。
// 数量は基準単位で正確に持っているので、丸めずに表示する。選んだ表示は覚えておく。
(function () {
  "use strict";

  var KEY = "quantityInBase";
  var toggle = document.getElementById("qtyBaseToggle");
  var SCALE = 100000; // 数量は小数5桁まで。整数で計算して、浮動小数の誤差を避ける。

  function number(scaled) {
    return (scaled / SCALE).toLocaleString("en-US", { maximumFractionDigits: 5 });
  }

  function format(el, inBase) {
    var base = Math.round(Number(el.dataset.base) * SCALE);
    var conversion = Math.round(Number(el.dataset.conversion) * SCALE);
    var unit = el.dataset.unit;
    var baseUnit = el.dataset.baseUnit;
    if (conversion === SCALE) {
      return number(base);
    }
    if (inBase) {
      return number(base) + baseUnit;
    }
    var sign = base < 0 ? "-" : "";
    var abs = Math.abs(base);
    var units = Math.floor(abs / conversion);
    var remainder = abs - units * conversion;
    if (units === 0 && remainder === 0) {
      return "0" + unit;
    }
    if (units === 0) {
      return sign + number(remainder) + baseUnit;
    }
    return sign + number(units * SCALE) + unit + (remainder === 0 ? "" : number(remainder) + baseUnit);
  }

  function render(inBase) {
    document.querySelectorAll(".js-qty").forEach(function (el) {
      el.textContent = format(el, inBase);
    });
  }

  if (toggle) {
    var saved = localStorage.getItem(KEY) === "1";
    toggle.checked = saved;
    render(saved);
    toggle.addEventListener("change", function () {
      localStorage.setItem(KEY, toggle.checked ? "1" : "0");
      render(toggle.checked);
    });
  }
})();
