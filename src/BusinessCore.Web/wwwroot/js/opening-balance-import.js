// 開始残高の CSV 取り込み：選んだファイルの切替日と基準日を、取り込む前の確認ダイアログに表示する。
// ここでは日付を見せるだけで、内容の検査はサーバーで行う。
(function () {
  "use strict";

  var file = document.getElementById("file");
  var button = document.getElementById("importButton");
  if (!file || !button) {
    return;
  }

  // 雛形の列の位置。
  var CLOSING = 3;
  var CUTOVER = 4;
  var AMOUNTS = [5, 6, 7];
  // ファイルを読み終える前に押した場合などに出す文。
  var DEFAULT_MESSAGE = button.dataset.confirm;

  /**
   * CSV を行と列に分ける（引用符で囲んだカンマと改行に対応する）。
   * @param {string} text CSV の文字列。
   * @returns {string[][]} 行の一覧。
   */
  function parse(text) {
    var rows = [];
    var row = [];
    var value = "";
    var quoted = false;
    for (var i = 0; i < text.length; i++) {
      var c = text[i];
      if (quoted) {
        if (c !== "\"") {
          value += c;
        } else if (text[i + 1] === "\"") {
          value += "\"";
          i++;
        } else {
          quoted = false;
        }
      } else if (c === "\"" && value === "") {
        quoted = true;
      } else if (c === ",") {
        row.push(value);
        value = "";
      } else if (c === "\n") {
        row.push(value);
        rows.push(row);
        row = [];
        value = "";
      } else if (c !== "\r") {
        value += c;
      }
    }
    if (value !== "" || row.length) {
      row.push(value);
      rows.push(row);
    }
    return rows;
  }

  /**
   * 取り込む行（金額がある行）かを返す。サーバーと同じく、金額がすべて空か0の行は取り込まない。
   * @param {string[]} row 行。
   * @returns {boolean} 取り込む行なら true。
   */
  function hasAmount(row) {
    return AMOUNTS.some(function (index) {
      var text = (row[index] || "").normalize("NFKC").replace(/[,¥\\\s]/g, "");
      return text !== "" && Number(text) !== 0;
    });
  }

  /**
   * 日付ごとの件数を、「2026/12/20（3件）」の形にまとめる。
   * @param {string[][]} rows 取り込む行。
   * @param {number} index 日付の列。
   * @returns {string} まとめた文字列。
   */
  function summarize(rows, index) {
    var counts = new Map();
    rows.forEach(function (row) {
      var date = (row[index] || "").trim() || "（空欄）";
      counts.set(date, (counts.get(date) || 0) + 1);
    });
    return Array.from(counts.keys()).sort().map(function (date) {
      return date + "（" + counts.get(date) + "件）";
    }).join("、");
  }

  /**
   * 確認ダイアログの文を作る。
   * @param {string} text CSV の文字列。
   * @returns {string} 確認の文。
   */
  function message(text) {
    var rows = parse(text).slice(1).filter(hasAmount);
    if (!rows.length) {
      return DEFAULT_MESSAGE;
    }
    return "次の内容で開始残高を登録します。\n切替日：" + summarize(rows, CUTOVER)
      + "\n基準日：" + summarize(rows, CLOSING) + "\nこの日付で実行してよろしいですか？";
  }

  // ファイルを選び直すたびに、確認の文を作り直す。
  file.addEventListener("change", function () {
    button.dataset.confirm = DEFAULT_MESSAGE;
    var selected = file.files[0];
    if (selected) {
      // Shift_JIS でも、日付と区切りは半角なので、UTF-8 として読んで差し支えない。
      selected.text().then(function (text) {
        button.dataset.confirm = message(text);
      });
    }
  });
})();
