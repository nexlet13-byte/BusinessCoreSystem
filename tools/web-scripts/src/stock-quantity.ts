// 在庫単位の数量を、小数（1.583箱）と、整数の単位＋端数の基準単位（1箱14本）で切り替える。
// 小数は小数第3位までで、4桁目を四捨五入する（表示用。在庫の数量は基準単位で正確に持っている）。選んだ表示は覚えておく。
(function () {
  "use strict";

  const KEY = "stockQuantitySplit";
  const toggle = document.getElementById("stockSplitToggle") as HTMLInputElement | null;
  const SCALE = 100000; // 数量は小数5桁まで。整数で計算して、浮動小数の誤差を避ける。
  const DECIMALS = 1000n; // 在庫単位の小数は3桁。

  /**
   * 整数にした数量を、表示用の文字列にする。
   * @param scaled - SCALE 倍した数量。
   * @returns 3桁区切りの数値。
   */
  function number(scaled: number): string {
    return (scaled / SCALE).toLocaleString("en-US", { maximumFractionDigits: 5 });
  }

  /**
   * 在庫単位の数量を、小数第3位に四捨五入（0.5 は絶対値が大きいほうへ）して表す。
   * @param base - SCALE 倍した基準単位の数量。
   * @param conversion - SCALE 倍した換算数量。
   * @param unit - 在庫単位。
   * @returns 「1.583箱」の形の文字列。
   */
  function decimalText(base: number, conversion: number, unit: string): string {
    const abs = BigInt(Math.abs(base));
    const divisor = BigInt(conversion);
    // 在庫単位の数量 × 1000 を、四捨五入した整数にする。
    const scaled = (2n * abs * DECIMALS + divisor) / (2n * divisor);
    const whole = scaled / DECIMALS;
    const fraction = (scaled % DECIMALS).toString().padStart(3, "0").replace(/0+$/, "");
    const sign = base < 0 && scaled !== 0n ? "-" : "";
    return sign + whole.toLocaleString("en-US") + (fraction === "" ? "" : "." + fraction) + unit;
  }

  /**
   * 在庫単位の数量を、整数の単位と端数の基準単位に分けて表す（丸めない）。
   * @param base - SCALE 倍した基準単位の数量。
   * @param conversion - SCALE 倍した換算数量。
   * @param unit - 在庫単位。
   * @param baseUnit - 基準単位。
   * @returns 「1箱14本」の形の文字列。
   */
  function splitText(base: number, conversion: number, unit: string, baseUnit: string): string {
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
   * 1つの数量を、表示の形に合わせて文字列にする。
   * @param el - data-base・data-conversion・data-unit・data-base-unit を持つ要素。
   * @param split - 「1箱14本」の形にするなら true。
   * @returns 表示する文字列。
   */
  function format(el: HTMLElement, split: boolean): string {
    const base = Math.round(Number(el.dataset["base"]) * SCALE);
    const conversion = Math.round(Number(el.dataset["conversion"]) * SCALE);
    const unit = el.dataset["unit"] ?? "";
    // 在庫単位がない（換算数量が1で単位名が空）なら、基準単位の数量をそのまま出す。
    if (conversion === SCALE && unit === "") {
      return number(base);
    }
    return split ? splitText(base, conversion, unit, el.dataset["baseUnit"] ?? "") : decimalText(base, conversion, unit);
  }

  /**
   * 画面のすべての数量を描き直す。
   * @param split - 「1箱14本」の形にするなら true。
   */
  function render(split: boolean): void {
    document.querySelectorAll<HTMLElement>(".js-stock-qty").forEach(function (el) {
      el.textContent = format(el, split);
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
