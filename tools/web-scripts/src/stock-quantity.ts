// 在庫単位の数量を、整数の単位＋端数（2ケース｜4本）と、小数（2.333ケース）で切り替える。
// 小数は小数第3位までで、4桁目を四捨五入する（表示用。在庫の数量は基準単位で正確に持っている）。選んだ表示は覚えておく。
(function () {
  "use strict";

  const KEY = "stockQuantityDecimal";
  const toggle = document.getElementById("stockDecimalToggle") as HTMLInputElement | null;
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
   * 在庫単位の数量を、整数の単位と端数の基準単位に分ける（丸めない）。
   * @param base - SCALE 倍した基準単位の数量。
   * @param conversion - SCALE 倍した換算数量。
   * @returns 整数の単位の数と、端数（SCALE 倍した基準単位。どちらも絶対値）。
   */
  function split(base: number, conversion: number): { units: number; remainder: number } {
    const abs = Math.abs(base);
    const units = Math.floor(abs / conversion);
    return { units, remainder: abs - units * conversion };
  }

  /**
   * 1つの数量を、表示の形と部分（整数の単位・端数・全体）に合わせて文字列にする。
   * @param el - data-base・data-conversion・data-unit・data-base-unit・data-part を持つ要素。
   * @param decimal - 小数（2.333ケース）で表すなら true。false なら「2ケース」「4本」の形。
   * @returns 表示する文字列。
   */
  function format(el: HTMLElement, decimal: boolean): string {
    const base = Math.round(Number(el.dataset["base"]) * SCALE);
    const conversion = Math.round(Number(el.dataset["conversion"]) * SCALE);
    const unit = el.dataset["unit"] ?? "";
    const baseUnit = el.dataset["baseUnit"] ?? "";
    const part = el.dataset["part"] ?? "all";
    // 在庫単位がない（換算数量が1で単位名が空）なら、基準単位の数量をそのまま出す（端数の部分は空）。
    if (conversion === SCALE && unit === "") {
      return part === "rest" ? "" : number(base);
    }
    if (decimal) {
      return part === "rest" ? "" : decimalText(base, conversion, unit);
    }
    const { units, remainder } = split(base, conversion);
    const sign = base < 0 ? "-" : "";
    const whole = (units === 0 ? "" : sign) + number(units * SCALE) + unit;
    const rest = remainder === 0 ? "" : sign + number(remainder) + baseUnit;
    if (part === "whole") {
      return whole;
    }
    if (part === "rest") {
      return rest;
    }
    return rest !== "" && units === 0 ? rest : whole + rest;
  }

  /**
   * 画面のすべての数量を描き直す。
   * @param decimal - 小数で表すなら true。
   */
  function render(decimal: boolean): void {
    document.querySelectorAll<HTMLElement>(".js-stock-qty").forEach(function (el) {
      el.textContent = format(el, decimal);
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
