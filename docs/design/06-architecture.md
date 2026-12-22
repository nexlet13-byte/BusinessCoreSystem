# 方式設計

[設計書の目次](README.md)

## 層の構成

```mermaid
flowchart TD
    Web["BusinessCore.Web<br/>画面・認可"] --> App["BusinessCore.Application<br/>ユースケース・入力・検索"]
    Web --> Infra["BusinessCore.Infrastructure<br/>EF Core・Identity・初期データ"]
    Infra --> App
    App --> Domain["BusinessCore.Domain<br/>業務ルール"]
```

| 層 | 責務 | 依存 |
|---|---|---|
| Domain | 税計算、締日、受注などの業務ルール。例外は `DomainException` | なし |
| Application | 画面の入力の受け取り、ユースケース、検索、帳票の内容。DB は `IAppDbContext`、PDF の描画は `IDeliveryNoteRenderer` を通して使う | Domain、EF Core の抽象 |
| Infrastructure | DbContext とマイグレーション、Identity、監査、採番、初期データ、帳票の描画（QuestPDF） | Application |
| Web | コントローラー、Razor、静的ファイル、認可 | Application、Infrastructure（組み立て） |

## 売上伝票まわりの構成

売上伝票（出荷・直接売上）は、あとから在庫や売上原価を足しても変更が散らばらないように、役割ごとに分けている。

| 層 | 構成 | 役割 |
|---|---|---|
| Domain | `SalesSlip`（partial 4 ファイル） | 状態、作成（`Ship`・`Direct`）、税、ライフサイクル（`Post`・`Reverse`・`Correct`・`CancelShipment`） |
| Application | `ShipmentService` | 受注からの出荷の準備・プレビュー・登録 |
| | `DirectSaleService` | 受注を通さない直接売上 |
| | `SalesSlipService` | 登録後の操作（検収・赤伝・訂正・出荷取消・請求日の変更） |
| | `SalesSlipQueryService` | 一覧・詳細の照会（データは変更しない） |
| | `SalesPosting` | 計上と仕訳、伝票の読み込み・保存の共通処理 |

### 在庫を足す場所

| やりたいこと | 足す場所 |
|---|---|
| 出荷で在庫を減らす（出庫） | `ShipmentService.CreateAsync` |
| 赤伝・訂正・出荷取消で在庫を戻す | `SalesSlipService` の `ReverseAsync`・`CorrectAsync`・`CancelShipmentAsync` |
| 計上で売上原価の仕訳を作る | `SalesPosting.PostAsync` |
| 赤伝・訂正の伝票・明細に項目を写す | `SalesSlip.CopyHeader`、`SalesSlipLine.CopyIdentity`・`Negated`（写す場所は 1 か所） |

### 整理の記録

挙動を変えずに、同じ処理の重複と大きなファイルを整理した。

- 会計年度の判定を `FiscalCalendar` にまとめた（元帳と入金で共通）。
- 結合テストの共通の土台を `IntegrationTestBase` にまとめた。
- 得意先の表示用の検索と日付の表示を、コントローラー共通の処理にまとめた。
- 売上伝票を上の構成に分けた（公開 API とテストの形は変えていない）。

## 帳票の共通部品

一覧表（得意先元帳・請求一覧表・売掛金年齢表・入金明細一覧・入金集計・入金残一覧・売掛金残高一覧表・売上集計）は、見た目や書式が帳票ごとにずれないように、共通の部品を使う。

| 部品 | 場所 | 役割 |
|---|---|---|
| 表のマスとページ番号 | `Infrastructure/Reports/ReportParts.cs` | 見出し・明細・小計・合計のマス（罫線・背景・余白）、「現在 / 全体」のページ番号 |
| CSV の書式 | `Application/Common/Csv.cs` | 金額（`Amount`）、数値（`Number`）、日付（`Date`＝yyyy/MM/dd、`IsoDate`＝yyyy-MM-dd）、書き出し・読み込み |
| 対象の絞り込み | `Application/Reports/ReportTargets.cs` | 得意先コードの範囲と営業担当者での絞り込み、担当者ごとのまとめ方。担当者は得意先マスタの値で絞る（売上集計だけは伝票の担当者で絞るので、`FindStaffAsync` で探して自分で絞る） |
| 集計の共通処理 | `Application/Reports/SummaryBuilder.cs`・`SummaryModel.cs`・`SummaryTable.cs`・`SummaryComparison.cs`・`SummaryRows.cs`、`Infrastructure/Reports/SummaryPdfRenderer.cs`、`Web/Views/Shared/_SummaryResult.cshtml` | 売上集計・入金集計に共通の、条件の確認、前年同期の重ね合わせ（日付を1年進めて今の期間に重ねる）、軸での分け方（1〜2段・小計）、CSV の組み立て、増減と前年比の計算。画面と PDF は、モデルが作る平らな表（`SummaryModel.ToTable()`）から同じ内容を出す（PDF は `SummaryPdfRenderer`、画面は部分ビュー `_SummaryResult`）。集計ごとの違い（元データの読み方、軸の種類、金額の列、帳票名）は各サービスとモデルに残す |

### 絞り込みの書き方と索引

- 得意先の範囲・担当者での絞り込みは、Id の一覧を作って IN 句で渡さない。`ReportTargets.Scope(db.Customers)` で得意先の問い合わせを受け取り、伝票・入金などの問い合わせに `scope.Any(c => c.Id == x.CustomerId)` と書いて、データベースの中で EXISTS として絞り込む。担当者と範囲の指定がなければ `Scope` は null で、絞り込まない。
- 画面に出す行の商品名や得意先名を引く、少数のキーでの引き当ては IN 句のままにしている（画面1ページ分や伝票1枚分で数が決まるもの）。帳票の明細に出す得意先名・商品名は、明細を1問い合わせで読むもの（売上明細一覧・受注残一覧）は本体の問い合わせに結合し、名称だけを別に引くもの（売上集計・売上明細CSV・総勘定元帳・請求先ごとの得意先元帳）はマスタをコードと名称の列だけ全件読む（実行計画で比べた結果は 04-database.md の「名称の引き当て」）。
- 日付と得意先をまとめて使う検索には、複合の索引を付けている：請求書（請求先・状態・締日・請求書番号）、売上伝票（得意先・売上日、請求先・売上日）。索引は、実行計画で効果を確かめたものだけを付けた（詳細は [04-database.md](04-database.md) の「索引の設計」）。

新しい帳票は、これらを使って作る。表のマスの見た目を変えるときは、`ReportParts` の1ファイルを直せば、一覧表に反映される（請求書・納品書は書式が別なので対象外）。

## 認証と認可

- ASP.NET Core Identity の Cookie 認証。有効期限は8時間（操作で延長）。ログインに5回続けて失敗するとロックする。
- すべての画面をログイン必須にし、ログイン画面などだけを匿名で開ける。
- 機能ごとの権限（照会・登録/変更・取消）を、部署の標準の権限と社員ごとの上書きで決める。`[RequirePermission]` でサーバー側で確認し、画面のボタンやメニューも同じ権限で出し分ける。権限はリクエストごとに読むので、設定がすぐ効く。ロールは管理者だけ（全権限）。
- すべての POST で偽造防止トークン（CSRF 対策）を確認する。
- デモユーザーのログインボタンは `Demo:Enabled`、印影画像の登録は `Demo:AllowImageUpload` で切り替える。デモユーザーのパスワードは推測できない乱数にする。
- 印影の画像は、ログインした利用者なら表示できる。応答には `nosniff` を付ける。

## データの整合性

| 項目 | 方式 |
|---|---|
| 排他制御 | 楽観ロック。`rowversion` を画面に持たせ、他の人が先に更新していたら上書きせずに知らせる |
| 監査 | 保存時にインターセプターが作成者・更新者・日時を記録する |
| 採番 | SQL Server の SEQUENCE（受注 `SO`、出荷・売上 `SL`、仕訳 `JE`、請求 `IV`、入金 `RC`） |
| 請求締め | 請求書、売上と入金の関連づけ、調整仕訳を1回の保存で反映する。伝票の行バージョンで二重請求を防ぐ |
| 二重登録の防止 | 登録画面の送信番号（SubmissionRecords の一意制約）を、伝票と同じ保存で記録する。同じ番号の2回目の送信は登録せず、登録済みの伝票を返す（ほぼ同時の送信も、一意制約で片方だけが通る）。送信番号は、記録を残したままにする（件数は伝票と同じ） |
| 出荷と計上 | 受注残、伝票、仕訳を1回の保存でまとめて反映する。受注の行バージョンで同時出荷を防ぐ |
| 接続の再試行 | データベースへの一時的な接続の失敗に備えて `EnableRetryOnFailure` を使う。そのため1つの業務操作は、原則1回の保存で完結させる |
| 月次残高（設計済み） | 仕訳の保存と同じ実行戦略・同じトランザクションで、その場で加算する（楽観ロックは使わない）。1つの業務操作が1回の保存で完結する、という約束は変えない |
| 日付 | 業務日付は日本時間（`BusinessCalendar`）。日時は UTC で保存し、表示で日本時間にする |

例外：印影の差し替えは、画像の保存と参照の更新を2回に分けて行う（画像の ID が必要なため）。

### 月次残高の更新（設計済み・未実装）

仕訳（`JournalEntry`）は追加だけで、変更・削除しない。月次残高（`MonthlyBalances`）は、仕訳を保存するときに同じトランザクションで更新する。

- **1か所で行う：** 仕訳は6つの業務（売上・入金・締め・開始残高・引当金の開始残高・引当金の繰入）が `JournalEntry.Create` / `Reverse` で作る。更新は業務ごとに書かず、`BusinessCoreDbContext.SaveChangesAsync` を上書きして、追加された仕訳の行から差分（月、科目、補助ごとの借方計・貸方計）を求めて足す。`AuditInterceptor` のような `SaveChanges` のインターセプターは、EF が自分のトランザクションを始める前に動くので使わない。追加された仕訳がない保存は、今までどおり `base` を呼ぶだけ（ログイン・マスタ・印影の保存に影響させない）。同期版（`SaveChanges`）も同じ作りにする。仕訳または仕訳明細が変更・削除として保存されようとしたら、エラーにする。
- **手順（実行戦略の中の1つのトランザクション）：**
  1. 実行戦略（`CreateExecutionStrategy().ExecuteAsync`）で包む。呼び出し側がすでにトランザクションを開いているときは、新しく開かず、それに参加する（再試行は呼び出し側に任せる）。
  2. トランザクションを開き、`base.SaveChangesAsync(acceptAllChangesOnSuccess: false)` で、伝票・仕訳などを保存する。
  3. 追加された仕訳から差分を求め、月次残高を更新する（保存の最後）。
  4. コミットし、成功してから `ChangeTracker.AcceptAllChanges()` で状態を確定する。
- **再試行しても仕訳が消えない：** このシステムは `EnableRetryOnFailure` を使うので、一時的な失敗（デッドロックを含む）では、手順の2〜3をやり直す。EF の普通の保存は、書き込みの直後にエンティティを「保存済み」にしてしまうので、コミットが失敗してやり直すと、仕訳が DB にないのに保存するものが何もなく、成功と返ってしまう。そのため、状態の確定はコミットの後に行い、差分は、やり直しのたびに、まだ追加のままのエンティティから求め直す。
- **同時に登録されても合う：** 同じ行（たとえば売上高の同じ月）には複数の登録が重なるので、楽観ロックではなく、その場で足す。行ごとに2文：`UPDATE … SET Debit = Debit + @d, Credit = Credit + @c`（`UPDLOCK, SERIALIZABLE`）を実行し、0行だったら `INSERT` する。`MERGE` は使わない。複数の行を1文でまとめて更新する書き方は、行の処理の順番が決まらず、デッドロックするので使わない。
- **ロックの順番：** 月次残高の更新は保存の最後にし、行は一意索引の順（科目、補助、月）に更新する。業務の行（伝票の行バージョンなど）を先に、月次残高を最後に取るので、待ち合いが循環しない。売上高・仮受消費税・現金のような補助のない行（その月のすべての売上登録が重なる行）をロックする時間も、コミットまでの短い間で済む。
- **確認すること（実装のときに測る）：** 保存1件あたりの追加の時間、同じ得意先・同じ売上高の行への同時登録での待ち、一括の請求締め（多数の得意先を1回の保存）での待ち、月次残高を読む帳票が書き込みの完了を待つ時間（READ_COMMITTED_SNAPSHOT が無効の環境）、既存の仕訳から作る移行の時間（60万伝票規模）、前期繰越の問い合わせの読み取りページ数（約10万 → 月次残高の行数）。
- **読む側：** 残高の問い合わせは、「全期間」と「日付より前」の2つにまとめ、今の使い方（`ReceivableLedger.Lines` を使う8か所と、元帳・年齢表・貸倒引当金）はそこから使う。求め方は [05-business-rules.md](05-business-rules.md) の「月次残高」の表。

### 外部キー制約を作らない

データの手直しをしやすくするため、業務テーブルには DB の外部キー制約を作らない（`NoForeignKeyMigrationsSqlGenerator`）。EF のモデルには関係を残す。

- 参照の正しさはアプリの業務処理で守る。マスタは削除しない。
- DB は参照切れを止めないので、手でデータを直した後は [check-references.sql](../sql/check-references.sql) を実行する。
- 関係を増やしたら確認 SQL にも足す（結合テストで一致を確認する）。

## 同梱データとデモデータ

- 郵便番号は日本郵便の公開データを変換して同梱し、メモリ上で引く（`tools/build-postal-data.js` で更新）。
- 受注が1件もない開発環境では、受注から請求締めまでのデモ用の取引を業務処理を通して作る（`Database:SeedDemoData`）。設定（`Database:SeedDemoHistory`）があれば、その前の24か月前から3か月前までの履歴も、月の順に（月の中は日付の順に）作る（前年同期比などの確認用。数量は季節の波と月ごとの伸び（足し算で1か月1%）で決め、乱数は使わない。取引先によっては前半だけ・後半だけにして、前年だけ・今年だけの行を作る）。履歴を作るのは新しい DB だけで、取引（受注・売上・入金・請求書・開始残高）がある DB には足さない（過去の売上が次の請求締めに混ざるため）。

## JSON API とダッシュボード（TypeScript）

- 売上ダッシュボード用に、**読み取り専用の JSON API** を 1 本持つ（`GET /api/sales-dashboard?from=&to=`、`SalesDashboardApiController`）。書き込みの API はない。
- 認証は画面と同じ Cookie。権限は売上集計と同じ（売上の照会）。`/api` で始まるパスは、未ログインなら 401、権限がなければ 403 を返し、ログイン画面へはリダイレクトしない（`Program.cs` の Cookie の `OnRedirectToLogin` / `OnRedirectToAccessDenied`）。条件の誤り（期間）は 400（ProblemDetails）。
- 集計は売上集計（`SalesSummaryService`）をそのまま使う（`SalesDashboardService`）ので、金額と伝票数は「売上集計」の画面と一致する。月別は前年同期つきで、売上のない月も 0 で返す。3つの集計（月別・得意先別・商品別）は、`SalesSummaryService.BuildManyAsync` で、売上の元データを1回ずつ読んで作る（1つずつ作ると同じデータを何度も読み、問い合わせが約9回になる。まとめて作ると約6回）。得意先・商品は上位 10 件と構成比。
- ブラウザ側は `tools/sales-dashboard`（React + TypeScript + Vite）。ビルドの成果物を `wwwroot/dashboard` に出力し、画面（`Views/Dashboard/Index.cshtml`）が読み込む。成果物はコミットせず、CI と Docker でビルドする（静的ファイルの一覧はビルドのときに決まるので、`dotnet build`・`publish` より前に作る）。
- API の形は、`SalesDashboardModel`（C#）と、TypeScript の `api/types.ts`・`api/parse.ts` の 3 か所を同じにする。食い違いは、JSON の見本（`tools/sales-dashboard/tests/contract/sales-dashboard.json`）を、C# の結合テスト（項目名が同じか）と TypeScript のテスト（`parseDashboard` で読めるか）の両方で使って見つける。
- 権限の網羅テスト（`PermissionCoverageTests`）は、JSON API（`ActionResult<T>` を返すアクション）も集め、権限のない人には 403 を返すことを確かめる。API を足して権限の指定を忘れると、そのテストで見つかる。

## 入力チェックとエラー

| 段階 | 内容 |
|---|---|
| 画面（jQuery Validation） | 必須、桁数、形式 |
| 入力クラスの属性 | 同じ内容をサーバーで確認 |
| ドメイン・ユースケース | 業務ルール（`DomainException`）。画面の上部に表示 |
| データベース | 一意制約、CHECK 制約（業務テーブルには外部キー制約を作らない） |

存在しないデータの指定は 404。開発環境以外では、想定外の例外は共通のエラー画面を表示する。

## 画面側の方針

- 税や金額の計算式は JavaScript に持たず、サーバーの計算結果を表示する。
- 画面固有の処理は `wwwroot/js` にまとめ、HTML にスクリプトを直接書かない。

| ファイル | 役割 |
|---|---|
| `master-lookup.js` | 虫眼鏡検索とコード入力 |
| `enter-navigation.js` | Enter キーでの項目移動（`data-` 属性で指定） |
| `sales-order-form.js` | 受注の明細行、納入先、合計の再計算 |
| `sales-slip-form.js` | 出荷の合計の再計算 |
| `entry-assist.js` | 区分のコード入力、取引状況の表示 |
| `receipt-form.js` | 入金の明細行と合計 |
| `postal-address.js` | 郵便番号から住所 |
| `customer-form.js` | 締め方などに応じた欄の表示切り替え |
| `site.js` | 確認ダイアログ、二重送信の防止などの共通処理 |

## テスト

| 種類 | 対象 | 方法 |
|---|---|---|
| 単体テスト（326件） | ドメインの業務ルール | xUnit |
| 結合テスト（574件） | 画面の送信から DB まで、権限、排他制御 | WebApplicationFactory と本物の SQL Server（CI はコンテナ、開発機は LocalDB も可） |
| Python ツールのテスト（119件） | 連携ツール（39件）と分析ツール（80件）の CSV の検証、集計、ABC 分析、出力 | pytest（CI は `python-tools` ジョブで ruff の検査と書式の確認も実行） |
| ダッシュボードのテスト（TypeScript、77件） | API の応答の検証、通信の失敗の種類、部品、画面全体の流れ | Vitest と Testing Library（CI は `frontend` ジョブで ESLint・型検査・ビルドも実行） |
| ブラウザテスト（33件） | 画面の JavaScript の動き（虫眼鏡、Enter 移動、区分の切り替え、合計の再計算） | Playwright |

画面の見た目（レイアウト）は自動テストの対象外で、ブラウザで確認している。

## CI と運用

- `main` 向けの Pull Request と `main` への push で、ビルド（警告はエラー扱い）とテストを実行する（GitHub Actions）。
- マイグレーションは `Database:MigrateOnStartup` が有効ならアプリの起動時に適用する。開発環境の既定は有効。
- 列の置き換えを含むマイグレーションは、登録済みのデータを移し替えてから古い列を削除する。
- CI には、ビルドとテストのほかに、ダッシュボードの検査とテスト（`frontend`：ESLint、tsc、Vitest、ビルド）と、Python ツールの検査とテスト（`python-tools`：ruff の検査と書式の確認、pytest）と、コンテナのビルドの確認（`docker-build`）がある。イメージをビルドしたあと、`docker compose up` でアプリと SQL Server を実際に起動し、ログイン画面が開くことまで確認する。
- Docker での起動は `docker compose up -d --build` で、ブラウザで `http://localhost:8080` を開く（起動時にデータベースの作成とデモ用のデータの投入を行う）。手順の詳細は README にある。

## 既知の制限

- 貸倒れにした売掛金の回収（償却債権取立益）は未対応。貸倒引当金は売掛金だけが対象（手形・電子記録債権は手形の機能のときに扱う）。
- 受注の得意先名・担当者名は、現在のマスタの名称を表示する（金額と、商品名・部署・納入先は受注した時点の値）。
- 土曜・日曜が営業日の会社には対応していない。
- 祝日は初期データの 2027年末まで。以降は手で登録する。
- 振込手数料の消費税は区分していない。
- 一覧の画面は、1ページを出すたびに条件に合う全行を読み、PDF・CSV にも件数の上限がない（売上明細一覧・入金明細一覧など）。件数が非常に多い期間では、期間を絞って使う。
- 帳票の PDF は保存せず、表示のたびに作る（発行の履歴や再発行の管理はしない）。印字するマスタの内容は出荷・締めの時点で保存するので、マスタを変えても同じ内容になる。
- 会計期間の締め（締めた期間への登録を禁止する仕組み）は未対応。
- 受注残の打ち切り（出荷しない残りを完了にする操作）は未対応。
- 売掛金の前期繰越・月末残高は、今は過去全期間の仕訳を足し上げて求めるので、仕訳が非常に多くなると遅くなる（索引では解決しない）。月次残高（`MonthlyBalances`）の設計は済んでいる（上の「月次残高の更新」と [05-business-rules.md](05-business-rules.md) の「月次残高」）。実装はこれから。
