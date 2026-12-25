// 数量の表示を、伝票の単位（1ケース14本）と基準単位（38本）で切り替える。
// 数量は基準単位で正確に持っているので、丸めずに表示する。選んだ表示は覚えておく。
(function () {
  "use strict";

  const KEY = "quantityInBase";
  const toggle = document.getElementById("qtyBaseToggle") as HTMLInputElement | null;
  const SCALE = 100000; // 数量は小数5桁まで。整数で計算して、浮動小数の誤差を避ける。

  /**
   * 整数にした数量を、表示用の文字列にする。
   * @param scaled - SCALE 倍した数量。
   * @returns 3桁区切りの数値。
   */
  function number(scaled: number): string {
    return (scaled / SCALE).toLocaleString("en-US", { maximumFractionDigits: 5 });
  }

  /**
   * 1つの数量を、表示する単位に合わせて文字列にする。
   * @param el - data-base・data-conversion・data-unit・data-base-unit を持つ要素。
   * @param inBase - 基準単位で表示するなら true。
   * @returns 表示する文字列。
   */
  function format(el: HTMLElement, inBase: boolean): string {
    const base = Math.round(Number(el.dataset["base"]) * SCALE);
    const conversion = Math.round(Number(el.dataset["conversion"]) * SCALE);
    const unit = el.dataset["unit"] ?? "";
    const baseUnit = el.dataset["baseUnit"] ?? "";
    if (conversion === SCALE) {
      return number(base);
    }
    if (inBase) {
      return number(base) + baseUnit;
    }
    const sign = base < 0 ? "-" : "";
    const abs = Math.abs(base);
    const units = Math.floor(abs / conversion);
    const remainder = abs - units * conversion;
    if (units === 0 && remainder === 0) {
      return "0" + unit;
    }
    if (units === 0) {
      return sign + number(remainder) + baseUnit;
    }
    return sign + number(units * SCALE) + unit + (remainder === 0 ? "" : number(remainder) + baseUnit);
  }

  /**
   * 画面のすべての数量を描き直す。
   * @param inBase - 基準単位で表示するなら true。
   */
  function render(inBase: boolean): void {
    document.querySelectorAll<HTMLElement>(".js-qty").forEach(function (el) {
      el.textContent = format(el, inBase);
    });
  }

  if (toggle) {
    const saved = localStorage.getItem(KEY) === "1";
    toggle.checked = saved;
    render(saved);
    // 切り替えを覚えて、描き直す。
    toggle.addEventListener("change", function () {
      localStorage.setItem(KEY, toggle.checked ? "1" : "0");
      render(toggle.checked);
    });
  }
})();
