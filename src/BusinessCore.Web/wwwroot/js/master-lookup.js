// コード入力＋虫眼鏡のマスタ検索。
// 画面側は .js-lookup[data-type] の中に、hidden の .js-lookup-id と _LookupField を置く。
// 選択・解除は、コンテナの "lookup:selected" / "lookup:cleared" イベントで受け取る。
// コンテナの data 属性:
//   data-include-inactive … 無効なマスタも対象にする（過去の伝票を探す検索条件）
//   data-outstanding="receipt|closing" … 無効な得意先は、入金・締めの対象が残っている場合だけにする
//   data-free             … 自由入力。コードの確定はせず、検索画面から値を入れるだけ（受注番号）
//   data-code-header / data-name-header … 検索画面の列見出し
//   data-parent           … 親の Id を持つ要素のセレクター（納入先は得意先で絞る）
//   data-value="name"     … 自由入力の欄で、コードではなく名称を入れる
/**
 * 検索画面の1件分のデータ（種類によって、追加の項目がある）。
 * @typedef {{id: number, code: string, name: string}} LookupItem
 */
window.MasterLookup = (function ($) {
  "use strict";

  var $modal = $("#lookupModal");
  var $keyword = $("#lookupKeyword");
  var $results = $("#lookupResults");
  var current = null; // 検索画面を開いた欄
  var page = 1;
  var items = [];
  var cursor = 0;
  var request = null;
  var timer = null;
  var shownKeyword = null; // 表示中の一覧を検索したキーワード
  var chooseWhenShown = false;
  var shown = false; // 検索画面が開ききっているか
  var choosing = false; // 項目を決定して、閉じている途中か

  // hidden の Id も入力チェックの対象にする（jQuery Validation は既定で hidden を無視する）。
  if ($.validator) {
    $.validator.setDefaults({ ignore: ":hidden:not(.js-lookup-id)" });
  }

  /**
   * @param {jQuery} $field 検索欄（.js-lookup）。
   * @returns {boolean} 無効なマスタも対象にするなら true。
   */
  function includeInactive($field) {
    return $field.is("[data-include-inactive]");
  }

  /**
   * @param {jQuery} $field 検索欄（.js-lookup）。
   * @returns {string} 無効な得意先を絞り込む画面の種類。指定がなければ空文字。
   */
  function outstanding($field) {
    return $field.data("outstanding") || "";
  }

  /**
   * @param {jQuery} $field 検索欄（.js-lookup）。
   * @returns {boolean} 自由入力の欄なら true。
   */
  function isFree($field) {
    return $field.is("[data-free]");
  }

  /**
   * 親（納入先の場合の得意先）の Id を返す。
   * @param {jQuery} $field 検索欄（.js-lookup）。
   * @returns {string} 親の Id。親がなければ空文字。
   */
  function parentId($field) {
    var selector = $field.data("parent");
    return selector ? $(selector).val() : "";
  }

  /**
   * コードを比較用に整える（全角を半角に、前後の空白を除き、大文字にする）。
   * @param {string} code 入力されたコード。
   * @returns {string} 整えたコード。
   */
  function normalize(code) {
    return (code || "").normalize("NFKC").trim().toUpperCase();
  }

  /**
   * 欄の下のメッセージを表示する。
   * @param {jQuery} $field 検索欄（.js-lookup）。
   * @param {string} text 文言。空なら非表示にする。
   */
  function message($field, text) {
    $field.find(".js-lookup-message").text(text || "").toggleClass("d-none", !text);
  }

  /**
   * 入力チェックのエラーが出ている欄は、値を選んだ時点でチェックし直す。
   * @param {jQuery} $field 検索欄（.js-lookup）。
   */
  function revalidate($field) {
    var $id = $field.find(".js-lookup-id");
    var $form = $id.closest("form");
    if ($form.data("validator") && $form.find("[data-valmsg-for='" + $id.attr("name") + "']").hasClass("field-validation-error")) {
      $form.validate().element($id);
    }
  }

  /**
   * 選択中の Id と名称を消す。消した場合は lookup:cleared を発生させる。
   * @param {jQuery} $field 検索欄（.js-lookup）。
   */
  function clear($field) {
    var had = $field.find(".js-lookup-id").val() !== "";
    $field.find(".js-lookup-id").val("");
    $field.find(".js-lookup-name").text("").removeAttr("title");
    if (had) {
      $field.trigger("lookup:cleared");
    }
  }

  /**
   * 選んだマスタを欄に反映して、lookup:selected を発生させる。
   * @param {jQuery} $field 検索欄（.js-lookup）。
   * @param {LookupItem} item 選んだマスタ。
   */
  function select($field, item) {
    $field.find(".js-lookup-id").val(item.id);
    var value = $field.data("value") === "name" ? item.name : item.code;
    $field.find(".js-lookup-code").val(value).data("resolved", item.code);
    $field.find(".js-lookup-name").text(item.name).attr("title", item.name);
    message($field, "");
    revalidate($field);
    $field.trigger("lookup:selected", [item]);
  }

  /**
   * 入力されたコードのマスタを取得する。完了を待てるように Promise を返す。
   * @param {jQuery} $field 検索欄（.js-lookup）。
   * @returns {Promise<boolean>} 該当するマスタを選べたら true。
   */
  function resolve($field) {
    var $code = $field.find(".js-lookup-code");
    var code = normalize($code.val());
    var pending = $field.data("pending");
    if (pending && pending.code === code) {
      return pending.promise;
    }
    if (!code) {
      $code.val("").removeData("resolved");
      message($field, "");
      clear($field);
      return $.Deferred().resolve(false).promise();
    }
    if ($code.data("resolved") === code && $field.find(".js-lookup-id").val()) {
      $code.val(code);
      return $.Deferred().resolve(true).promise();
    }

    var deferred = $.Deferred();
    $field.data("pending", { code: code, promise: deferred.promise() });
    var request = { type: $field.data("type"), code: code, includeInactive: includeInactive($field), parentId: parentId($field), outstanding: outstanding($field) };
    $.getJSON($modal.data("codeUrl"), request)
      .done(function (item) {
        // 応答を待つ間に入力が変わっていたら、古い応答は捨てる。
        if (normalize($code.val()) === code) {
          select($field, item);
          deferred.resolve(true);
        } else {
          deferred.resolve(false);
        }
      })
      .fail(function (xhr) {
        if (normalize($code.val()) === code) {
          clear($field);
          message($field, xhr.status === 404 ? "該当するコードがありません。" : "取得できませんでした。");
        }
        deferred.resolve(false);
      })
      .always(function () {
        $field.removeData("pending");
      });
    return deferred.promise();
  }

  /**
   * 検索結果の一覧を、選択位置を反映して描き直す。
   */
  function render() {
    $results.empty();
    items.forEach(function (item, index) {
      $("<tr>", { "class": index === cursor ? "table-primary" : "", "data-index": index, role: "button" })
        .append($("<td>", { "class": "font-monospace", text: item.code }))
        .append($("<td>", { text: item.name }))
        .appendTo($results);
    });
    if (items.length === 0) {
      $results.append($("<tr>").append($("<td>", { colspan: 2, "class": "text-muted text-center", text: "該当するデータはありません。" })));
    }
  }

  /**
   * 今のキーワードとページで検索し、一覧を表示する。前の検索は中止する。
   */
  function search() {
    if (request) {
      request.abort();
    }
    clearTimeout(timer);
    var keyword = $keyword.val();
    var query = {
      type: current.data("type"), keyword: keyword, page: page,
      includeInactive: includeInactive(current), parentId: parentId(current), outstanding: outstanding(current)
    };
    request = $.getJSON($modal.data("searchUrl"), query)
      .done(function (result) {
        items = result.items;
        shownKeyword = keyword;
        cursor = 0;
        render();
        // Enter が先に押されていた場合：候補が1件に絞れたときだけ決定する。
        if (chooseWhenShown && items.length === 1) {
          choose(0);
        }
        chooseWhenShown = false;
        $("#lookupCount").text("全 " + result.totalCount + " 件（" + result.page + " / " + result.totalPages + "）");
        $("#lookupPrev").prop("disabled", !result.hasPrevious);
        $("#lookupNext").prop("disabled", !result.hasNext);
      });
  }

  /**
   * 検索画面を開く。
   * @param {jQuery} $field 検索欄（.js-lookup）。
   */
  function open($field) {
    // 親（得意先）が決まっていない納入先は検索しない。
    if ($field.data("parent") && !parentId($field)) {
      message($field, "先に得意先を選んでください。");
      return;
    }
    current = $field;
    page = 1;
    items = [];
    shownKeyword = null;
    chooseWhenShown = false;
    $results.empty();
    $keyword.val("");
    $("#lookupModalTitle").text($field.find(".js-lookup-open").attr("aria-label").replace("を検索", "の検索"));
    var codeHeader = $field.data("codeHeader") || "コード";
    var nameHeader = $field.data("nameHeader") || "名称";
    $("#lookupCodeHeader").text(codeHeader);
    $("#lookupNameHeader").text(nameHeader);
    $keyword.attr("placeholder", codeHeader + "・" + nameHeader + "で検索");
    bootstrap.Modal.getOrCreateInstance($modal[0]).show();
    search();
  }

  /**
   * 一覧の項目を決定して、検索画面を閉じる。
   * @param {number} index 一覧の何件目か（0 始まり）。
   */
  function choose(index) {
    var item = items[index];
    if (!item || choosing) {
      return;
    }
    choosing = true;
    var $field = current;
    $modal.one("hidden.bs.modal", function () {
      choosing = false;
      select($field, item);
      $field.trigger("lookup:chosen");
    });
    // 開くアニメーションの途中の hide() は Bootstrap に無視されるので、開ききってから閉じる。
    if (shown) {
      hide();
    } else {
      $modal.one("shown.bs.modal", hide);
    }
  }

  /**
   * 検索画面を閉じる。
   */
  function hide() {
    bootstrap.Modal.getOrCreateInstance($modal[0]).hide();
  }

  // 検索画面が開いたら、キーワード欄にカーソルを置く。
  $modal.on("shown.bs.modal", function () {
    shown = true;
    $keyword.trigger("focus");
  });

  // 閉じ始めたら、開ききった状態ではなくなる。検索は中止する
  // （閉じた後に届いた結果で項目が決定され、次に開いた検索画面が閉じたり、前の欄に値が入ったりしないように）。
  $modal.on("hide.bs.modal", function () {
    shown = false;
    chooseWhenShown = false;
    clearTimeout(timer);
    if (request) {
      request.abort();
    }
  });

  // キーワードを打ち終わるのを少し待ってから検索する。
  $keyword.on("input", function () {
    chooseWhenShown = false;
    clearTimeout(timer);
    timer = setTimeout(function () {
      page = 1;
      search();
    }, 250);
  });

  // 上下キーで候補を移動し、Enter で決定する。
  $keyword.on("keydown", function (event) {
    if (event.originalEvent.isComposing || event.keyCode === 229) {
      return;
    }
    if (event.key === "ArrowDown" || event.key === "ArrowUp") {
      event.preventDefault();
      cursor = Math.max(0, Math.min(items.length - 1, cursor + (event.key === "ArrowDown" ? 1 : -1)));
      render();
    } else if (event.key === "Enter") {
      event.preventDefault();
      if ($keyword.val() === shownKeyword) {
        choose(cursor);
      } else {
        // 一覧が入力に追いついていないので、古い候補は選ばずに検索し直す。
        chooseWhenShown = true;
        page = 1;
        search();
      }
    }
  });

  // 一覧の行を押したら決定する。
  $results.on("click", "tr[data-index]", function () {
    choose(Number(this.dataset.index));
  });
  // 前のページ・次のページ。
  $("#lookupPrev").on("click", function () { page--; search(); });
  $("#lookupNext").on("click", function () { page++; search(); });

  // 明細の追加行でも動くように、イベントは document に委譲する。
  $(document).on("click", ".js-lookup-open", function () {
    open($(this).closest(".js-lookup"));
  });

  // コード欄の F2 でも検索画面を開く。
  $(document).on("keydown", ".js-lookup-code", function (event) {
    if (event.key === "F2") {
      event.preventDefault();
      open($(this).closest(".js-lookup"));
    }
  });

  // Enter で項目を移動しない登録フォーム（得意先など）では、コード欄の Enter で送信せず、マスタを取得する。
  // 送信すると、コードから Id を取得する前に、未選択のまま保存されてしまう。
  $(document).on("keydown", ".js-lookup-code", function (event) {
    var $form = $(this).closest("form");
    if (event.key !== "Enter" || $form.attr("method") !== "post" || $form.is("[data-enter-nav]")) {
      return;
    }
    // 日本語入力の変換を確定する Enter では、取得も送信もしない。
    if (event.originalEvent.isComposing || event.keyCode === 229) {
      return;
    }
    event.preventDefault();
    var $field = $(this).closest(".js-lookup");
    if (!isFree($field)) {
      resolve($field);
    }
  });

  // 打ち直し中は、前に選んだ Id が残ったまま送信されないようにする。
  $(document).on("input", ".js-lookup-code", function () {
    var $field = $(this).closest(".js-lookup");
    if (isFree($field)) {
      // 打ち直したら、前に選んだ名称は消す。
      $field.find(".js-lookup-name").text("").removeAttr("title");
      return;
    }
    $(this).removeData("resolved");
    message($field, "");
    clear($field);
  });

  // コード欄の入力が確定したら、マスタを取得する。
  $(document).on("change", ".js-lookup-code", function () {
    var $field = $(this).closest(".js-lookup");
    if (!isFree($field)) {
      resolve($field);
    }
  });

  // コードを打ってすぐ登録ボタンを押した場合は、取得の完了を待ってから送信する。
  $(document).on("click", "form [type='submit']", function (event) {
    var button = this;
    var waiting = $(button.form).find(".js-lookup").map(function () {
      var pending = $(this).data("pending");
      return pending ? pending.promise : null;
    }).get();
    if (waiting.length) {
      event.preventDefault();
      $.when.apply($, waiting).always(function () { button.click(); });
    }
  });

  return { resolve: resolve };
})(jQuery);
