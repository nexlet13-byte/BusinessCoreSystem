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
window.MasterLookup = (function ($) {
  "use strict";

  const $modal = $("#lookupModal");
  const $keyword = $("#lookupKeyword");
  const $results = $("#lookupResults");
  let current: JQuery | null = null; // 検索画面を開いた欄
  let page = 1;
  let items: LookupItem[] = [];
  let cursor = 0;
  let request: JQuery.jqXHR | null = null;
  let timer: ReturnType<typeof setTimeout> | undefined;
  let shownKeyword: string | null = null; // 表示中の一覧を検索したキーワード
  let chooseWhenShown = false;
  let shown = false; // 検索画面が開ききっているか
  let choosing = false; // 項目を決定して、閉じている途中か

  // hidden の Id も入力チェックの対象にする（jQuery Validation は既定で hidden を無視する）。
  if ($.validator) {
    $.validator.setDefaults({ ignore: ":hidden:not(.js-lookup-id)" });
  }

  /**
   * @param $field - 検索欄（.js-lookup）。
   * @returns 無効なマスタも対象にするなら true。
   */
  function includeInactive($field: JQuery): boolean {
    return $field.is("[data-include-inactive]");
  }

  /**
   * @param $field - 検索欄（.js-lookup）。
   * @returns 無効な得意先を絞り込む画面の種類。指定がなければ空文字。
   */
  function outstanding($field: JQuery): string {
    return ($field.data("outstanding") as string | undefined) || "";
  }

  /**
   * @param $field - 検索欄（.js-lookup）。
   * @returns 自由入力の欄なら true。
   */
  function isFree($field: JQuery): boolean {
    return $field.is("[data-free]");
  }

  /**
   * 親（納入先の場合の得意先）の Id を返す。
   * @param $field - 検索欄（.js-lookup）。
   * @returns 親の Id。親がなければ空文字。
   */
  function parentId($field: JQuery): string {
    const selector = $field.data("parent") as string | undefined;
    return selector ? String($(selector).val() ?? "") : "";
  }

  /**
   * コードを比較用に整える（全角を半角に、前後の空白を除き、大文字にする）。
   * @param code - 入力されたコード。
   * @returns 整えたコード。
   */
  function normalize(code: string | undefined): string {
    return (code || "").normalize("NFKC").trim().toUpperCase();
  }

  /**
   * 欄の下のメッセージを表示する。
   * @param $field - 検索欄（.js-lookup）。
   * @param text - 文言。空なら非表示にする。
   */
  function message($field: JQuery, text: string): void {
    $field.find(".js-lookup-message").text(text || "").toggleClass("d-none", !text);
  }

  /**
   * 入力チェックのエラーが出ている欄は、値を選んだ時点でチェックし直す。
   * @param $field - 検索欄（.js-lookup）。
   */
  function revalidate($field: JQuery): void {
    const $id = $field.find(".js-lookup-id");
    const $form = $id.closest("form");
    if ($form.data("validator") && $form.find("[data-valmsg-for='" + $id.attr("name") + "']").hasClass("field-validation-error")) {
      $form.validate().element($id);
    }
  }

  /**
   * 選択中の Id と名称を消す。消した場合は lookup:cleared を発生させる。
   * @param $field - 検索欄（.js-lookup）。
   */
  function clear($field: JQuery): void {
    const had = $field.find(".js-lookup-id").val() !== "";
    $field.find(".js-lookup-id").val("");
    $field.find(".js-lookup-name").text("").removeAttr("title");
    if (had) {
      $field.trigger("lookup:cleared");
    }
  }

  /**
   * 選んだマスタを欄に反映して、lookup:selected を発生させる。
   * @param $field - 検索欄（.js-lookup）。
   * @param item - 選んだマスタ。
   */
  function select($field: JQuery, item: LookupItem): void {
    $field.find(".js-lookup-id").val(item.id);
    const value = $field.data("value") === "name" ? item.name : item.code;
    $field.find(".js-lookup-code").val(value).data("resolved", item.code);
    $field.find(".js-lookup-name").text(item.name).attr("title", item.name);
    message($field, "");
    revalidate($field);
    $field.trigger("lookup:selected", [item]);
  }

  /**
   * 入力されたコードのマスタを取得する。完了を待てるように Promise を返す。
   * @param $field - 検索欄（.js-lookup）。
   * @returns 該当するマスタを選べたら true。
   */
  function resolve($field: JQuery): JQuery.Promise<boolean> {
    const $code = $field.find(".js-lookup-code");
    const code = normalize($code.val() as string);
    const pending = $field.data("pending") as { code: string; promise: JQuery.Promise<boolean> } | undefined;
    if (pending && pending.code === code) {
      return pending.promise;
    }
    if (!code) {
      $code.val("").removeData("resolved");
      message($field, "");
      clear($field);
      return $.Deferred<boolean>().resolve(false).promise();
    }
    if ($code.data("resolved") === code && $field.find(".js-lookup-id").val()) {
      $code.val(code);
      return $.Deferred<boolean>().resolve(true).promise();
    }

    const deferred = $.Deferred<boolean>();
    $field.data("pending", { code: code, promise: deferred.promise() });
    const lookupRequest = { type: $field.data("type") as string, code: code, includeInactive: includeInactive($field), parentId: parentId($field), outstanding: outstanding($field) };
    $.getJSON($modal.data("codeUrl") as string, lookupRequest)
      .done(function (item: LookupItem) {
        // 応答を待つ間に入力が変わっていたら、古い応答は捨てる。
        if (normalize($code.val() as string) === code) {
          select($field, item);
          deferred.resolve(true);
        } else {
          deferred.resolve(false);
        }
      })
      .fail(function (xhr) {
        if (normalize($code.val() as string) === code) {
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
  function render(): void {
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
  function search(): void {
    if (request) {
      request.abort();
    }
    clearTimeout(timer);
    const keyword = $keyword.val() as string;
    const query = {
      type: current!.data("type") as string, keyword: keyword, page: page,
      includeInactive: includeInactive(current!), parentId: parentId(current!), outstanding: outstanding(current!)
    };
    request = $.getJSON($modal.data("searchUrl") as string, query)
      .done(function (result: SearchResult) {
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
   * @param $field - 検索欄（.js-lookup）。
   */
  function open($field: JQuery): void {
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
    $("#lookupModalTitle").text(($field.find(".js-lookup-open").attr("aria-label") ?? "").replace("を検索", "の検索"));
    const codeHeader = ($field.data("codeHeader") as string | undefined) || "コード";
    const nameHeader = ($field.data("nameHeader") as string | undefined) || "名称";
    $("#lookupCodeHeader").text(codeHeader);
    $("#lookupNameHeader").text(nameHeader);
    $keyword.attr("placeholder", codeHeader + "・" + nameHeader + "で検索");
    bootstrap.Modal.getOrCreateInstance($modal[0]!).show();
    search();
  }

  /**
   * 一覧の項目を決定して、検索画面を閉じる。
   * @param index - 一覧の何件目か（0 始まり）。
   */
  function choose(index: number): void {
    const item = items[index];
    if (!item || choosing) {
      return;
    }
    choosing = true;
    const $field = current!;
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
  function hide(): void {
    bootstrap.Modal.getOrCreateInstance($modal[0]!).hide();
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
    if ((event.originalEvent as KeyboardEvent).isComposing || event.keyCode === 229) {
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
  $results.on("click", "tr[data-index]", function (event) {
    choose(Number((event.currentTarget as HTMLElement).dataset["index"]));
  });
  // 前のページ・次のページ。
  $("#lookupPrev").on("click", function () { page--; search(); });
  $("#lookupNext").on("click", function () { page++; search(); });

  // 明細の追加行でも動くように、イベントは document に委譲する。
  $(document).on("click", ".js-lookup-open", function (event) {
    open($(event.currentTarget as HTMLElement).closest(".js-lookup"));
  });

  // コード欄の F2 でも検索画面を開く。
  $(document).on("keydown", ".js-lookup-code", function (event) {
    if (event.key === "F2") {
      event.preventDefault();
      open($(event.currentTarget as HTMLElement).closest(".js-lookup"));
    }
  });

  // Enter で項目を移動しない登録フォーム（得意先など）では、コード欄の Enter で送信せず、マスタを取得する。
  // 送信すると、コードから Id を取得する前に、未選択のまま保存されてしまう。
  $(document).on("keydown", ".js-lookup-code", function (event) {
    const $form = $(event.currentTarget as HTMLElement).closest("form");
    if (event.key !== "Enter" || $form.attr("method") !== "post" || $form.is("[data-enter-nav]")) {
      return;
    }
    // 日本語入力の変換を確定する Enter では、取得も送信もしない。
    if ((event.originalEvent as KeyboardEvent).isComposing || event.keyCode === 229) {
      return;
    }
    event.preventDefault();
    const $field = $(event.currentTarget as HTMLElement).closest(".js-lookup");
    if (!isFree($field)) {
      resolve($field);
    }
  });

  // 打ち直し中は、前に選んだ Id が残ったまま送信されないようにする。
  $(document).on("input", ".js-lookup-code", function (event) {
    const $code = $(event.currentTarget as HTMLElement);
    const $field = $code.closest(".js-lookup");
    if (isFree($field)) {
      // 打ち直したら、前に選んだ名称は消す。
      $field.find(".js-lookup-name").text("").removeAttr("title");
      return;
    }
    $code.removeData("resolved");
    message($field, "");
    clear($field);
  });

  // コード欄の入力が確定したら、マスタを取得する。
  $(document).on("change", ".js-lookup-code", function (event) {
    const $field = $(event.currentTarget as HTMLElement).closest(".js-lookup");
    if (!isFree($field)) {
      resolve($field);
    }
  });

  // コードを打ってすぐ登録ボタンを押した場合は、取得の完了を待ってから送信する。
  $(document).on("click", "form [type='submit']", function (event) {
    const button = event.currentTarget as HTMLButtonElement;
    const waiting = $(button.form!).find(".js-lookup").map(function () {
      const pending = $(this).data("pending") as { promise: JQuery.Promise<boolean> } | undefined;
      return pending ? pending.promise : null;
    }).get();
    if (waiting.length) {
      event.preventDefault();
      $.when(...waiting).always(function () { button.click(); });
    }
  });

  return { resolve: resolve };
})(jQuery);
