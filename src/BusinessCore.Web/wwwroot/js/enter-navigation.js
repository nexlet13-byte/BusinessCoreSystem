// 伝票を見ながら打つための、Enter キーでの項目移動。
// <form data-enter-nav data-enter-lines="#明細の tbody" data-enter-add="#行追加ボタン"> に適用する。
//   Enter … 次の項目 / Shift+Enter … 前の項目
//   最終行の最後の項目で Enter … 行を追加
//   最終行のコードが空のまま Enter … 明細を終えて、その次の項目へ
// 虫眼鏡や削除ボタンは tabindex="-1" にして飛ばす。
(function ($) {
  "use strict";

  var FIELDS = "input:not([type='hidden']):not([type='file']), select, textarea, button[type='submit']";
  var waiting = false;

  /**
   * フォームの中で、Enter で移動する対象の項目を画面の順に返す。
   * @param {jQuery} $form 対象のフォーム。
   * @returns {jQuery} 表示中で入力できる項目。
   */
  function fields($form) {
    return $form.find(FIELDS).filter(":visible:enabled:not([readonly]):not([tabindex='-1'])");
  }

  /**
   * 項目にカーソルを移し、入力欄なら内容を全選択する。
   * @param {HTMLElement|undefined} element 移動先。なければ何もしない。
   */
  function focus(element) {
    if (!element) {
      return;
    }
    element.focus();
    // 次の値をそのまま上書きできるように、全選択する。
    if (element.tagName === "INPUT" && element.type !== "date") {
      element.select();
    }
  }

  /**
   * 現在の項目から、前後の項目へ移る。
   * data-enter-skip の欄は、Enter で進むときに飛ばす（Shift+Enter や Tab では移れる）。
   * @param {jQuery} $form 対象のフォーム。
   * @param {HTMLElement} element 現在の項目。
   * @param {number} step 進む数（1 は次、-1 は前）。
   */
  function move($form, element, step) {
    var $all = fields($form);
    var index = Math.max(0, $all.index(element) + step);
    while (step > 0 && index < $all.length - 1 && $all.eq(index).is("[data-enter-skip]")) {
      index++;
    }
    focus($all.get(index));
  }

  /**
   * 明細より後ろの最初の項目（消費税の調整欄、登録ボタンなど）へ移る。
   * @param {jQuery} $form 対象のフォーム。
   * @param {jQuery} $lines 明細の tbody。
   */
  function leaveLines($form, $lines) {
    var table = $lines.closest("table")[0];
    var next = fields($form).filter(function () {
      return !$.contains(table, this) && (table.compareDocumentPosition(this) & Node.DOCUMENT_POSITION_FOLLOWING);
    }).get(0);
    focus(next);
  }

  /**
   * Enter で次へ進む。明細の行では、コードの確定・明細の終了・行の追加も行う。
   * @param {jQuery} $form 対象のフォーム。
   * @param {HTMLElement} element 現在の項目。
   */
  function forward($form, element) {
    var $element = $(element);
    var $lines = $($form.data("enterLines"));
    var $row = $element.closest("tr");
    var inLines = $lines.length > 0 && $.contains($lines[0], element);
    var isLastRow = inLines && $row.is($lines.children("tr").last());

    if ($element.hasClass("js-lookup-code")) {
      if (!$element.val().trim()) {
        if (isLastRow) {
          leaveLines($form, $lines);
        } else {
          move($form, element, 1);
        }
        return;
      }
      // コードの取得を待ってから移る。該当がなければその場に残す。
      waiting = true;
      window.MasterLookup.resolve($element.closest(".js-lookup")).done(function (found) {
        waiting = false;
        if (found) {
          move($form, element, 1);
        } else {
          focus(element);
        }
      });
      return;
    }

    // data-enter-end の欄が最終行で空なら、明細を終える。
    if (isLastRow && $element.is("[data-enter-end]") && !$element.val().trim()) {
      leaveLines($form, $lines);
      return;
    }

    // 行の最後の項目（飛ばす欄は除く）で Enter を押したら、行を追加する。
    if (isLastRow && fields($form).filter(function () {
      return $.contains($row[0], this) && !$(this).is("[data-enter-skip]");
    }).last().is(element)) {
      var $add = $($form.data("enterAdd"));
      if ($add.length && !$add.prop("disabled")) {
        $add.trigger("click"); // 追加した行のコードにカーソルが移る
        return;
      }
    }

    move($form, element, 1);
  }

  // Enter / Shift+Enter の受け付け。
  $(document).on("keydown", "form[data-enter-nav]", function (event) {
    if (event.key !== "Enter" || event.ctrlKey || event.altKey || event.metaKey) {
      return;
    }
    // 日本語入力の変換を確定する Enter では移動しない。
    if (event.originalEvent.isComposing || event.keyCode === 229) {
      return;
    }
    var element = event.target;
    // 登録ボタンの上の Enter は送信。その他のボタンやリンクは通常どおり。
    if (element.tagName === "BUTTON" || element.tagName === "A" || element.tagName === "TEXTAREA") {
      return;
    }

    event.preventDefault(); // Enter でフォームを送信しない
    if (waiting) {
      return;
    }

    var $form = $(this);
    if (event.shiftKey) {
      move($form, element, -1);
    } else {
      forward($form, element);
    }
  });

  // 検索画面で選んだあとは、次の項目へ移る。
  $(document).on("lookup:chosen", "form[data-enter-nav] .js-lookup", function () {
    var $form = $(this).closest("form");
    move($form, $(this).find(".js-lookup-code")[0], 1);
  });
})(jQuery);
