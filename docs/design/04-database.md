# データベース設計

[設計書の目次](README.md)

SQL Server。テーブルは EF Core のマイグレーションで作成する。下の定義は、マイグレーションを適用した実際のデータベースから取り出したもの。

## ER 図（業務テーブル）

```mermaid
erDiagram
    Customers ||--o{ Customers : "請求先"
    Customers ||--o{ DeliveryDestinations : "納入先を持つ"
    Customers ||--o{ SalesOrders : "受注する"
    DeliveryDestinations |o--o{ SalesOrders : "納入先"
    BankBranches ||--o{ BankAccounts : "口座を持つ"
    Warehouses |o--o{ CompanyProfiles : "既定の倉庫"
    Warehouses ||--o{ InventoryOpenings : "開始在庫の倉庫"
    InventoryOpenings ||--|{ InventoryOpeningLines : "開始在庫の明細"
    Products ||--o{ InventoryBalances : "在庫"
    Warehouses ||--o{ InventoryBalances : "在庫"
    Products ||--o{ InventoryMovements : "受払"
    Suppliers |o--o{ JournalLines : "補助（買掛金）"
    Departments |o--o{ Employees : "所属"
    Departments ||--o{ DepartmentAccessRules : "部署の標準の権限"
    Employees ||--o{ EmployeeAccessRules : "社員ごとの上書き"
    ApiClients ||--o{ ApiClientAccessRules : "トークンの権限"
    Departments |o--o{ SalesOrders : "受注時点の部署"
    Employees |o--o{ Customers : "営業担当"
    Employees |o--o{ SalesOrders : "担当"
    Warehouses |o--o{ SalesOrders : "出荷元の倉庫（任意）"
    SalesOrders ||--|{ SalesOrderLines : "明細"
    SalesOrders ||--o{ SalesOrderTaxAdjustments : "消費税の手入力"
    Units ||--o{ Products : "単位"
    Products ||--o{ ProductUnits : "販売単位"
    Units ||--o{ ProductUnits : "単位"
    Products ||--o{ SalesOrderLines : "商品"
    SalesOrders ||--o{ SalesSlips : "分割出荷"
    SalesSlips ||--|{ SalesSlipLines : "明細"
    SalesSlips ||--|{ SalesSlipTaxes : "税率ごとの消費税"
    SalesSlips |o--o| SalesSlips : "赤伝"
    SalesSlips |o--o{ SalesSlips : "訂正"
    SalesSlips |o--o| JournalEntries : "売上の仕訳"
    SalesSlips |o--o| JournalEntries : "売上原価の仕訳"
    Warehouses |o--o{ SalesSlips : "出荷元の倉庫"
    JournalEntries ||--|{ JournalLines : "仕訳明細"
    Accounts ||--o{ JournalLines : "勘定科目"
    Accounts ||--o{ MonthlyBalances : "勘定科目（月次残高）"
    Customers ||--o{ Invoices : "請求先"
    Invoices ||--o{ InvoiceTaxes : "税率ごとの消費税"
    Invoices |o--o{ SalesSlips : "請求した伝票"
    Invoices |o--o{ Receipts : "載せた入金"
    Customers ||--o{ Receipts : "入金"
    Customers ||--o{ OpeningBalances : "開始残高"
    OpeningBalances |o--o| JournalEntries : "開始残高の仕訳"
    AllowanceProvisions |o--o| JournalEntries : "貸倒引当金の設定の仕訳"
    AllowanceOpeningBalances |o--o| JournalEntries : "貸倒引当金の開始残高の仕訳"
    PayrollPostings |o--o| JournalEntries : "給与の支給（納付）の仕訳"
    PayrollPostings |o--o| JournalEntries : "会社負担の仕訳"
    PayrollPostings |o--o| JournalEntries : "支給（納付）の取消の赤仕訳"
    PayrollPostings |o--o| JournalEntries : "会社負担の取消の赤仕訳"
    SalesSlips |o--o{ Receipts : "現金売りの入金"
    Receipts ||--|{ ReceiptLines : "入金明細"
    Customers |o--o{ UnmatchedReceipts : "候補の請求先"
    BankAccounts |o--o{ UnmatchedReceipts : "入金先"
    Receipts |o--o| UnmatchedReceipts : "確定した入金"
    Customers ||--o{ CustomerPayerAliases : "振込名義"
    BankAccounts ||--o{ ReceiptLines : "振込先"
    Suppliers |o--o{ ReceiptLines : "相殺の仕入先"
    Suppliers ||--o{ PurchaseOrders : "発注する"
    Warehouses ||--o{ PurchaseOrders : "入荷先"
    PurchaseOrders ||--|{ PurchaseOrderLines : "明細"
    Suppliers ||--o{ Receivings : "入荷する"
    Warehouses ||--o{ Receivings : "入荷先"
    Receivings ||--|{ ReceivingLines : "明細"
    PurchaseOrderLines |o--o{ ReceivingLines : "発注から入荷"
    Products ||--o{ ReceivingLines : "入荷する商品"
    JournalEntries |o--o{ Receivings : "入荷・取消の仕訳"
    Suppliers ||--o{ PurchaseReturns : "返品する"
    Warehouses ||--o{ PurchaseReturns : "出庫元"
    PurchaseReturns ||--|{ PurchaseReturnLines : "明細"
    Products ||--o{ PurchaseReturnLines : "返品する商品"
    JournalEntries |o--o{ PurchaseReturns : "返品・取消の仕訳"
    SupplierInvoices |o--o{ PurchaseReturns : "仕入を確定"
    PurchaseReturnLines |o--o{ SupplierInvoiceLines : "赤伝との突き合わせ"
    Suppliers ||--o{ SupplierInvoices : "請求する"
    SupplierInvoices ||--|{ SupplierInvoiceLines : "明細"
    SupplierInvoices ||--|{ SupplierInvoiceTaxes : "税率ごとの内訳"
    SupplierInvoices |o--o{ Receivings : "仕入を確定"
    ReceivingLines |o--o{ SupplierInvoiceLines : "突き合わせ"
    Accounts |o--o{ SupplierInvoiceLines : "入荷に結びつかない行"
    JournalEntries |o--o{ SupplierInvoices : "確定・取消の仕訳"
    Products ||--o{ PurchaseOrderLines : "発注する商品"
    LineCategories
    SealImages |o--o| CompanyProfiles : "社印"
    SealImages |o--o| Employees : "担当者印"
    Holidays
```

このほかに、ASP.NET Core Identity の `AspNet*` テーブル（ユーザー・ロール）がある。社員とログインユーザーは `Employees.UserName` で対応づける。

## 共通の方針

| 項目 | 方針 |
|---|---|
| 主キー | `int` の自動採番（`Id`）。業務上のコードは別の列にして一意制約を付ける |
| 外部キー | ER 図と下の定義の「FK」は論理的な関係。**業務テーブルには DB の外部キー制約を作らない**（データの手直しをしやすくするため。ログイン用の `AspNet*` は除く）。参照の正しさはアプリで守り、手で直した後は [check-references.sql](../sql/check-references.sql) で参照切れを確認する |
| 削除 | マスタは削除せず `IsActive` で無効にする |
| 伝票の内容 | 商品名・単位・税区分・部署・納入先は、伝票に当時の値を保存する |
| 金額と数量 | 金額（円）は `decimal(18,0)`、単価は `decimal(18,3)`、換算数量は `decimal(18,3)`。数量は、受注の明細が `decimal(18,2)`、出荷・売上の明細と出荷済み・失注の数量が `decimal(18,5)` |
| 日付と時刻 | 業務日付は `date`（日本時間で決める）。作成・更新日時は UTC |
| 列挙値 | `int` で保存し、列のコメントに値の意味を書く |
| 伝票番号 | SQL Server の SEQUENCE で採番（受注 `SO`、出荷・売上 `SL`、仕訳 `JE`、請求 `IV`、入金 `RC`、開始在庫 `IO`、発注 `PO`、入荷 `RV`、仕入（請求書）`PI`、仕入返品 `RT` ＋数字8桁の固定桁。例：`SL00000123`）。欠番はありうる。桁を固定するのは、文字列として並べたときに番号の順になるようにするため（桁が増えると `SL1000000` が `SL999999` より前に並ぶ）。上限は1種類あたり 99,999,999 番で、超える番号は発行せずエラーにする（列は10文字）。主キー `Id`（int、約21億）とは別。以前の6桁の番号は、移行（`FixedWidthDocumentNumbers`）で8桁に直す（直すのは、番号の列と、アプリが書いた文章の番号＝取消・赤伝・現金売りの備考と仕訳の摘要。利用者が書いた備考は直さない。200文字ぎりぎりで、直すと列の長さを超える文章は直さずに残す。移行の間だけ、問い合わせの待ち時間を30分にする。仕訳60万件・売上伝票60万件のダミーデータで 2分33秒かかり、既定の30秒を超えた）。移行の前に外へ出した番号（印刷した納品書・請求書、PDF のファイル名、連携ツールが持つ伝票番号）は、直らない。画面の検索と元伝票番号の入力は、以前の6〜7桁の番号を入れても8桁に直して探す。連携ツール（`tools/sales-sender`）は、移行の後に同じ伝票を送り直すと、番号が変わっているので別の伝票として二重に登録される。移行の後は、送り直さない |
| DB の制約 | CHECK 制約：得意先の入金日（1〜28 または 99）、受注明細の数量・換算数量（0より大きい）と出荷済数量（0〜数量×換算数量）、仕訳明細の借方・貸方（どちらか一方が0）と得意先・仕入先（NULL か 1以上。月次残高は補助なしを0で持つため）と補助は得意先か仕入先の一方だけ、月次残高の月（月の初日）と補助は一方だけ。一意制約は各テーブルの「一意制約」を参照（請求書と社員のログインユーザー名は、条件つきの一意制約） |

### 監査項目（明細と税の内訳のテーブル、月次残高を除く、すべての業務テーブル）

| 列 | 型 | 説明 |
|---|---|---|
| CreatedAt / CreatedBy | datetime2 / nvarchar(256) | 作成日時（UTC）と作成者。保存時に自動で記録 |
| UpdatedAt / UpdatedBy | datetime2 / nvarchar(256) | 更新日時（UTC）と更新者 |
| RowVersion | rowversion | 楽観ロック |

明細と税の内訳は、親の伝票・仕訳と一緒に保存し、親の監査項目と行バージョンで管理する。月次残高は、仕訳から作り直せる集計で、加算の更新だけで保つので、監査項目も行バージョンも持たない。

## 索引の設計

一意制約の索引は、各テーブルの「一意制約」に書いている。ここでは、検索のために付けた索引と、列の並べ方の考え方を書く。

### 列の並べ方（複合索引は順番が大事）

- 先頭の列から順に使われる。**先頭列を条件に使わない検索には効かない**（例：(AccountId, CustomerId) は、得意先だけの検索には使えない）。
- 順番は、**「＝」で絞る列を先に、範囲（日付の期間）や並び替えの列を後に**する。例：(CustomerId, SalesDate) は「この得意先の、この期間」を、得意先で絞ってから日付の順に読める。
- 先頭の列が同じで、列が少ない索引は不要（(CustomerId, SalesDate) があれば、CustomerId だけの索引は要らない）。EF Core は外部キーの列に自動で索引を作るが、これらの複合索引がある列の単独の索引は、マイグレーションで外している。
- 部分一致（`LIKE '%語%'`、画面の「コード・名称に含む」検索）には索引が効かない。マスタ画面の検索はこの形なので、件数が増えたら別の方法（前方一致やキーワードの索引）を考える。
- 絞り込みで Id の一覧を IN 句で渡さず、EXISTS で問い合わせる（[06-architecture.md](06-architecture.md) の「絞り込みの書き方と索引」）。EXISTS の内側は、得意先の主キーで引く。

### 検索のために付けた索引

| テーブル | 索引（列の順） | 使う検索 | 順番の理由 |
|---|---|---|---|
| Invoices | (CustomerId, Status, ClosingDate, InvoiceNumber) | 請求先ごとの最新の有効な請求書（入金残一覧・請求の最新の請求書の判定） | ＝で絞る請求先・状態を先に、最新を決める締日・請求書番号（降順で読む）を後に |
| SalesSlips | (CustomerId, SalesDate) | 得意先ごとの期間内の伝票（得意先元帳・売上明細一覧・売上集計） | 得意先で絞ってから、期間の範囲 |
| SalesSlips | (BillingCustomerId, SalesDate) | 請求先ごとの期間内の伝票（請求先ごとの元帳） | 同上 |
| SalesSlips | (BillingCustomerId, InvoiceId) | 請求先ごとの未請求・請求済みの伝票（請求締め） | 請求先で絞ってから、請求書の有無（InvoiceId が null か） |
| SalesSlips | (SalesDate)、(ShipmentDate)、(BillingDate) | 期間だけで絞る一覧と、請求締めの対象 | 日付だけの検索（得意先を指定しない集計） |
| SalesOrders | (OrderDate) | 期間だけで絞る受注の一覧 | 日付だけの検索 |
| JournalEntries | (EntryDate) | 仕訳の日付の範囲（試算表・元帳） | 日付だけの検索 |
| Receipts | (CustomerId, ReceiptDate) | 得意先ごとの期間内の入金（入金画面・元帳・入金残一覧・請求先を指定した入金明細一覧、請求先を指定した入金集計。請求先も担当者も指定しない一覧は Receipts を全部読む） | 得意先で絞ってから、期間の範囲 |
| Receipts | (InvoiceId)、(SalesSlipId) | 請求書に載せた入金、現金売りの入金（伝票ごと）を探す | ＝で1つの親から子を探す |

### 実行計画で確かめた結果（効いた索引と、付けなかった索引）

売上伝票 60万件・仕訳明細 120万件・請求書 18万件・受注 30万件・入金 20万件（明細20万行）・得意先 5,000社のダミーデータ（LocalDB）で、論理読み取り数（読んだページ数）を、索引を付ける前と後で比べた。EF が使うパラメーターつきの問い合わせに近い条件（実行時に値を見て計画を立てる）で測っている。

| 帳票の検索 | 付ける前 | 付けた後 |
|---|---|---|
| 売上明細一覧（1社） | 12,412 | 172 |
| 売上集計（1社） | 12,300 | 60 |
| 得意先元帳の売上（得意先ごと・1社） | 12,407 | 167 |
| 得意先元帳（請求先ごと・1社） | 19,834 | 7,594 |
| 売上明細一覧（コードの範囲・約200社） | 14,219 | 2,923 |
| 売上集計（コードの範囲・約200社） | 12,368 | 5,365 |

- 付けたのは、売上伝票の (CustomerId, SalesDate) と (BillingCustomerId, SalesDate)。
- **付けなかった索引：** 仕訳明細の (AccountId, CustomerId)（INCLUDE で被覆にしても約11万→約10万にしか減らなかった）と、受注の (Status, OrderDate)（使われなかった）。売掛金の前期繰越や残高は、過去全期間の仕訳を足し上げる問い合わせなので、索引では絞れない（この数字は設計時の実験のもので、今回の再測定との違いは「MonthlyBalances」の節の測定に書いた）。月ごとの残高（`MonthlyBalances`）を持つ設計にした（下の「MonthlyBalances（月次残高）」と [05-business-rules.md](05-business-rules.md) の「月次残高」。書き込みと、残高・前期繰越・試算表・年齢表・貸倒引当金の読み取りは実装済み。測定結果は「MonthlyBalances」の節）。
- 入金明細一覧で、約5年分の入金のうち3か月分を、請求先を指定せずに引いた検索は 4,672 ページ。Receipts に (ReceiptDate) の索引を付けても、使われず、読むページ数も 4,672 のまま変わらなかったので、索引は付けていない。請求先を1社指定した検索は、既存の (CustomerId, ReceiptDate) で 78 ページ（コードの範囲・約200社は 4,584 ページ）。
- 値を見ない（変数に入れただけの）問い合わせでは、1社の検索でも索引が使われなかった。実際のアプリはパラメーターで渡すので使われる。

### 名称の引き当て（帳票の得意先名・商品名）

帳票の明細に出す得意先名・商品名の引き当て方を、同じダミーデータ（得意先 5,000社）で比べた。

| 引き当て方 | 論理読み取り数 | 備考 |
|---|---|---|
| 得意先をコードと名称の列だけ全件読む（5,000社） | 104 | 基準 |
| 得意先を Id の一覧（`IN`。5,000件。EF Core は OPENJSON に変換する）で引く（旧） | 10,000 | 1件ずつ主キーで探す。件数が増えるほど増える |
| 売上伝票に EXISTS でつなぎ、期間内の伝票がある得意先だけ読む（3か月・得意先と請求先の OR） | 5,764 | CPU 10.7 秒。OR で計画が崩れた |
| 同上（得意先だけの EXISTS） | 3,074 | |
| 同上（得意先の EXISTS と請求先の EXISTS を OR） | 51,256 | 検索が1万回 |
| 仕訳明細に EXISTS でつなぎ、期間内の仕訳に出る取引先だけ読む（1か月） | 7,077 | 期間を縮めても読み取りが減らない（3か月でも同じ） |
| 商品をコードの列だけ全件読む（2万件） | 67 | 基準 |
| 商品を Id の一覧（`IN`。2万件）で引く（旧） | 40,000 | |
| 売上明細に EXISTS でつなぎ、期間内に売れた商品だけ読む（3か月） | 8,259 | 売上明細（8,140）を読む |
| 売上伝票（3か月・約3万件）だけを読む／得意先を結合して読む | 5,689／5,793 | 結合で増えるのは得意先の104ページだけ |
| 売上伝票×明細に、得意先と商品を結合して読む（3か月） | 8,140＋2,970＋104＋232 | 結合した名称の分は、商品232ページ・得意先104ページ |

- **明細を1問い合わせで読む帳票**（売上明細一覧・受注残一覧）は、本体の問い合わせに得意先・商品を**結合**して名称を一緒に読む（商品のない明細は左結合）。Id の一覧を作って `IN` で引き直さない。
- **取引の問い合わせとは別に名称だけを引く帳票**（売上集計・売上明細CSV・総勘定元帳・請求先ごとの得意先元帳）は、マスタをコードと名称の列だけ**全件**読む。マスタは取引より桁が小さく（得意先 5,000社で 104ページ）、取引に EXISTS でつないで「出てくる分だけ」に絞るより、読み取りが少なかった。売上集計は、軸に使うマスタだけを読む。
- 全件読みの読み取りは、列を絞っても、コードと名称を覆う索引がなければクラスター化索引（行全体）を読むので、ページ数は行の幅で決まる（上の値はダミーの細い行のもの。減るのは主に転送量とアプリ側のオブジェクトの量）。
- マスタが数十万件に増えたときは、この方法を見直す（結合に寄せる）。

### 一括締め（請求先の Id の一覧と、請求先ごとの繰り返し）

`ClosingService.CloseAsync` は、締める請求先の Id の一覧を `Contains`（EF Core は OPENJSON に変換する）で引き、請求先ごとに売上・入金・前回の請求書などを読んで請求書を作る。IN 句と請求先ごとの繰り返しが重くないかを、書き換える前に測った。**結論は、どちらも今は直さない。**

**Id の一覧（IN 句）。** 同じダミーデータ（得意先 5,000社、半数に請求先を付けた）で、請求先として扱う得意先の条件（売上伝票の EXISTS と月次残高の相関サブクエリを含む）に、Id の一覧を足した場合と足さない場合を比べた。

| 条件 | CPU | 得意先の論理読み取り数 |
|---|---|---|
| Id の一覧 5,000件 | 47 ms | 10,000（1件ずつ主キーで探す） |
| Id の一覧 20件 | 0 ms | 40 |
| 一覧なし（全件） | 15 ms | 15 |

読み取りのページ数は多いが、時間は誤差の範囲で、時間の大半は条件の EXISTS の中（売上伝票 8,242ページ）にかかる。一括締めの Id は画面で選んだ請求先で、多くても数千件なので、書き換えても効果がない（帳票の絞り込みで IN をやめたのは、1問い合わせごとに数万件の一覧を渡していたため。本来の効果は読み取りの桁が変わるときに出る）。

**請求先ごとの繰り返し。** 請求先 1 件につき売上 1 枚を作り、一括で締めた（結合テストの DB、LocalDB）。

| 請求先数 | 時間 | 1件あたり |
|---|---|---|
| 100 | 0.63 秒 | 6.3 ms |
| 400 | 2.25 秒 | 5.6 ms |

- 件数に比例する。5,000 請求先なら約 28 秒の見込み（月末の一括締めとして許せる長さ。締めの途中で止まっても、保存は最後の1回なので、請求書は中途半端に残らない）。
- 1請求先あたり約 10 回の問い合わせ（売上・入金・前回の請求書・開始残高・得意先・請求書番号・印字用の内容）で、SQL Server の実行時間は全体で約 160 ms にすぎない。時間は問い合わせの往復と、EF Core の処理にかかっている。
- 読み込みを請求先でまとめれば、問い合わせは 3 回前後に減って、半分程度になる見込み。ただ、請求書の金額を決めるコードの組み替えになり、月末に 28 秒が 14 秒になる程度の効果に見合わないので見送った。請求先が数万社に増えたときは、この節を見直す。

### 外部キーの列に自動で付く索引

DB の外部キー制約は作らないが、EF Core は外部キーの列に索引を作る。親から子を探す検索に使われる。主なもの：SalesSlipLines・SalesOrderLines の商品（ProductId）、SalesOrders の担当者・部署・納入先、SalesSlips の担当者・部署・受注・元の伝票、Customers の請求先・担当者、Employees の部署、JournalLines の得意先・仕入先、ReceiptLines の銀行口座・仕入先。月次残高は得意先との関係をモデルに作らないので、この索引はない。明細・税の内訳の親（SalesSlipId など）は、(親の Id, 行番号) の一意制約の索引が先頭列で兼ねる。

## テーブル定義

NULL 欄の「○」は NULL を許可する列。監査項目は省略。

### 会社・組織

#### CompanyProfiles（会社マスタ（1件））

| 列 | 型 | NULL | キー | 説明 |
|---|---|---|---|---|
| Id | int |  | PK | 主キー |
| Name | nvarchar(100) |  |  | 名称 |
| InvoiceRegistrationNumber | nvarchar(14) |  |  | 適格請求書発行事業者の登録番号 |
| PostalCode | nvarchar(8) | ○ |  | 郵便番号 |
| Address | nvarchar(200) | ○ |  | 住所 |
| Phone | nvarchar(20) | ○ |  | 電話番号 |
| BankAccount | nvarchar(200) | ○ |  | 振込先 |
| TaxRounding | int |  |  | 消費税の端数処理（1=切捨、2=四捨五入、3=切上） |
| Address2 | nvarchar(100) | ○ |  | 住所2（建物名） |
| Email | nvarchar(100) | ○ |  | メールアドレス |
| Fax | nvarchar(20) | ○ |  | FAX番号 |
| FiscalClosingMonth | int |  |  | 決算月 |
| NameKana | nvarchar(100) | ○ |  | カナ |
| RepresentativeName | nvarchar(50) | ○ |  | 代表者名 |
| RepresentativeTitle | nvarchar(30) | ○ |  | 代表者の役職 |
| SealImageId | int | ○ | FK → SealImages | 印影の画像 |
| SealLayout | int |  |  | 帳票の印影（1=社印のみ、2=社印と担当者印） |
| DefaultWarehouseId | int | ○ | FK → Warehouses | 既定の倉庫（入荷などの倉庫の初期値。空は未設定。有効な倉庫だけ選べる） |
| AmountRounding | int |  |  | 金額の端数処理 |
| TaxCalculationUnit | int |  |  | 消費税の計算単位（1=請求、2=伝票、3=明細） |
| HolidayAdjustment | int |  |  | 入金日が休日の場合（1=前営業日、2=翌営業日、3=調整しない） |

#### Departments（部署マスタ）

| 列 | 型 | NULL | キー | 説明 |
|---|---|---|---|---|
| Id | int |  | PK | 主キー |
| Code | nvarchar(10) |  |  | コード |
| Name | nvarchar(50) |  |  | 名称 |
| IsActive | bit |  |  | 有効（false は新規に選べない） |

一意制約：(Code)

#### Employees（社員マスタ）

| 列 | 型 | NULL | キー | 説明 |
|---|---|---|---|---|
| Id | int |  | PK | 主キー |
| Code | nvarchar(10) |  |  | コード |
| Name | nvarchar(50) |  |  | 名称 |
| NameKana | nvarchar(50) | ○ |  | カナ |
| DepartmentId | int | ○ | FK → Departments | 所属部署 |
| UserName | nvarchar(256) | ○ |  | ログインユーザー名 |
| SealImageId | int | ○ | FK → SealImages | 印影の画像 |
| IsActive | bit |  |  | 有効（false は新規に選べない） |

一意制約：(Code)、(UserName)（UserName が空でないものだけ。ログインできない社員は複数あってよい）

#### SealImages（電子印の画像）

| 列 | 型 | NULL | キー | 説明 |
|---|---|---|---|---|
| Id | int |  | PK | 主キー |
| ContentType | nvarchar(20) |  |  | 画像の種類（image/png, image/jpeg） |
| Content | varbinary(max) |  |  | 画像データ |

#### Holidays（休日マスタ）

| 列 | 型 | NULL | キー | 説明 |
|---|---|---|---|---|
| Id | int |  | PK | 主キー |
| Date | date |  |  | 休日の日付 |
| Name | nvarchar(50) |  |  | 名称 |

一意制約：(Date)

### 取引先

#### Customers（得意先マスタ）

| 列 | 型 | NULL | キー | 説明 |
|---|---|---|---|---|
| Id | int |  | PK | 主キー |
| Code | nvarchar(10) |  |  | 得意先コード |
| Name | nvarchar(100) |  |  | 得意先名 |
| NameKana | nvarchar(100) | ○ |  | カナ |
| Honorific | nvarchar(10) |  |  | 敬称（御中／様） |
| PostalCode | nvarchar(8) | ○ |  | 郵便番号 |
| Address | nvarchar(200) | ○ |  | 住所 |
| Phone | nvarchar(20) | ○ |  | 電話番号 |
| PaymentMonthOffset | int |  |  | 入金月（0=当月、1=翌月…） |
| PaymentDayValue | int |  |  | 入金日（1-28、99=末日） |
| RevenueRecognitionBasis | int |  |  | 売上計上基準（1=出荷日、2=検収、3=売上日（起票日）、4=納品日） |
| IsActive | bit |  |  | 有効（false は新規に選べない） |
| SealLayout | int | ○ |  | 帳票の印影（null=会社の設定） |
| AmountRounding | int | ○ |  | 金額の端数処理（null=会社の設定） |
| TaxCalculationUnit | int | ○ |  | 消費税の計算単位（null=会社の設定） |
| TaxRounding | int | ○ |  | 消費税の端数処理（null=会社の設定） |
| IsExportTrade | bit |  |  | 輸出免税の取引か（受注・直接売上の初期値。既定は false） |
| BillingCustomerId | int | ○ | FK → Customers | 請求先（null=この得意先に請求） |
| ClosingDayValues | nvarchar(50) |  |  | 締日の一覧（1-28、99=末日） |
| SettlementType | int |  |  | 取引区分（1=掛け、2=現金） |
| ClosingType | int |  |  | 締め方（1=日付締め、2=都度締め） |
| PaymentDaysAfter | int |  |  | 締日からの日数 |
| PaymentTerm | int |  |  | 入金予定の決め方（1=月と日、2=締日からの日数） |
| HolidayAdjustment | int | ○ |  | 入金日が休日の場合（1=前営業日、2=翌営業日、3=調整しない、null=会社の設定） |
| StaffEmployeeId | int | ○ | FK → Employees | 営業担当者（null=担当者なし） |

一意制約：(Code)

#### DeliveryDestinations（納入先マスタ）

| 列 | 型 | NULL | キー | 説明 |
|---|---|---|---|---|
| Id | int |  | PK | 主キー |
| CustomerId | int |  | FK → Customers | 得意先 |
| Code | nvarchar(10) |  |  | コード |
| Name | nvarchar(100) |  |  | 名称 |
| PostalCode | nvarchar(8) | ○ |  | 郵便番号 |
| Address | nvarchar(200) | ○ |  | 住所 |
| Phone | nvarchar(20) | ○ |  | 電話番号 |
| IsActive | bit |  |  | 有効（false は新規に選べない） |

一意制約：(CustomerId, Code)

### 仕入先・倉庫

#### Suppliers（仕入先マスタ）

| 列 | 型 | NULL | キー | 説明 |
|---|---|---|---|---|
| Id | int |  | PK | 主キー |
| Code | nvarchar(10) |  |  | 仕入先コード（半角英数字とハイフン。大文字にそろえる） |
| Name | nvarchar(100) |  |  | 仕入先名 |
| NameKana | nvarchar(100) | ○ |  | 仕入先名のカナ |
| InvoiceRegistrationNumber | nvarchar(14) | ○ |  | 適格請求書発行事業者の登録番号（T＋13桁。形式と検査用数字を確かめる。空は登録なし） |
| ClosingDayValue | int |  |  | 締日（1〜28、99=末日） |
| PaymentMonthOffset | int |  |  | 支払月（0=当月、1=翌月…） |
| PaymentDayValue | int |  |  | 支払日（1〜28、99=末日） |
| TaxRounding | int | ○ |  | 消費税の端数処理（空は会社の設定） |
| IsActive | bit |  |  | 有効（false は新しい伝票で選べない） |

一意制約：(Code)。CHECK 制約：締日・支払日は 1〜28 か 99。得意先と違い、締日は1つだけで、都度締めはない。
支払予定日は、締日から `PaymentMonthOffset` と `PaymentDayValue` で求める（`Supplier.PaymentDueDateFor`）。当月払いは、支払日が締日以降であること。

#### PurchaseOrders（発注）と PurchaseOrderLines（発注明細）

仕入先への注文。入荷するまで、仕訳も在庫も動かない（Phase 3 PR4a）。番号は `PO` ＋数字8桁。

| 列（PurchaseOrders） | 型 | NULL | キー | 説明 |
|---|---|---|---|---|
| Id | int |  | PK | 主キー |
| OrderNumber | nvarchar(10) |  |  | 発注番号（一意） |
| SupplierId | int |  | FK → Suppliers | 仕入先 |
| WarehouseId | int |  | FK → Warehouses | 入荷先の倉庫（1伝票1倉庫） |
| OrderDate / ExpectedDate | date / date（○） |  |  | 発注日／納期（空は未定。発注日以降） |
| Note | nvarchar(200) | ○ |  | 備考 |
| TaxRounding / AmountRounding | int |  |  | 発注時点の消費税・金額の端数処理（仕入先の設定、なければ会社の設定。伝票単位で税を計算する） |
| Status | int |  |  | 1=発注済、2=一部入荷、3=入荷完了、4=打ち切り、9=取消 |

| 列（PurchaseOrderLines） | 型 | 説明 |
|---|---|---|
| PurchaseOrderId, LineNo | int | 発注と行番号（1〜50行） |
| ProductId | int（FK → Products） | 商品（在庫を管理する商品だけ） |
| ProductName | nvarchar(100) | 発注時点の商品名 |
| Unit / BaseUnit / ConversionQuantity | nvarchar(10) / nvarchar(10) / decimal(18,3) | 発注した単位（基準単位かケースなど）、基準単位の名称、1単位あたりの基準単位の数 |
| Quantity | decimal(18,2) | 数量（発注した単位）。基準単位の数量は 数量×換算数量 |
| UnitPrice | decimal(18,3) | 単価（税抜。発注した単位あたり。初期値は単位ごとの仕入単価、なければ 原価単価×換算数量） |
| TaxCategory | int | 発注時点の税区分 |
| Amount | decimal(18,0) | 金額（税抜。数量×単価を端数処理） |
| ReceivedQuantity | decimal(18,5) | 入荷した数量（基準単位。検品に合格した数量。入荷の取消で減る）。発注残は 数量×換算数量 − この値 |

一意制約：PurchaseOrders (OrderNumber)、PurchaseOrderLines (PurchaseOrderId, LineNo)。CHECK 制約：数量>0、換算数量>0。

#### Receivings（入荷）と ReceivingLines（入荷明細）

検品して在庫に入れる（検収基準。Phase 3 PR4b）。番号は `RV` ＋数字8桁。金額は、仕入先の請求書で確定するまでは暫定（発注の単価、発注のない入荷は商品の原価単価）。登録した入荷は変更できず、誤りは取り消して登録し直す。

| 列（Receivings） | 型 | NULL | キー | 説明 |
|---|---|---|---|---|
| Id | int |  | PK | 主キー |
| ReceivingNumber | nvarchar(10) |  |  | 入荷番号（一意） |
| SupplierId | int |  | FK → Suppliers | 仕入先 |
| WarehouseId | int |  | FK → Warehouses | 入荷先の倉庫（1伝票1倉庫） |
| ReceivingDate | date |  |  | 入荷日（在庫と仕訳の日付。2000-01-01〜今日） |
| Note | nvarchar(200) | ○ |  | 備考 |
| TaxRounding / AmountRounding | int |  |  | 入荷時点の消費税・金額の端数処理 |
| Status | int |  |  | 1=入荷済、9=取消 |
| JournalEntryId / CancelJournalEntryId | int / int（○） |  | FK → JournalEntries | 入荷の仕訳／取消の仕訳（赤仕訳） |
| SupplierInvoiceId | int（○） |  | FK → SupplierInvoices | 仕入を確定した請求書（空なら未仕入。請求書の取消で空に戻る） |

| 列（ReceivingLines） | 型 | 説明 |
|---|---|---|
| ReceivingId, LineNo | int | 入荷と行番号（1〜50行） |
| PurchaseOrderLineId | int（○。FK → PurchaseOrderLines） | 元の発注明細（発注のない入荷は空） |
| ProductId | int（FK → Products） | 商品 |
| ProductName / Unit / BaseUnit / ConversionQuantity | 入荷時点の値 | 品名、入荷した単位、基準単位、換算数量 |
| Quantity / RejectedQuantity | decimal(18,2) | 納品された数量／検品で不合格にした数量（入荷した単位）。合格 ＝ 納品 − 不合格 |
| UnitPrice | decimal(18,3) | 暫定の単価（税抜。入荷した単位あたり） |
| TaxCategory | int | 入荷時点の税区分（発注から入荷する行は発注時点の区分） |
| Amount | decimal(18,0) | 金額（税抜。合格した数量×単価を端数処理。在庫に入る評価額と同じ） |

一意制約：Receivings (ReceivingNumber)、ReceivingLines (ReceivingId, LineNo)。CHECK 制約：納品>0、0≦不合格≦納品、換算数量>0。

#### SupplierInvoices（仕入先の請求書）・SupplierInvoiceLines・SupplierInvoiceTaxes

入荷と突き合わせて仕入を確定する（Phase 3 PR6a）。番号は `PI` ＋数字8桁。登録と確定は同じ操作で、登録した請求書は変更できず、誤りは取り消して登録し直す。

| 列（SupplierInvoices） | 型 | NULL | キー | 説明 |
|---|---|---|---|---|
| InvoiceNumber | nvarchar(10) |  |  | 社内の番号（一意） |
| SupplierId | int |  | FK → Suppliers | 仕入先 |
| SupplierInvoiceNumber | nvarchar(30) |  |  | 仕入先が付けた請求書番号（確定している間は、同じ仕入先で一意＝状態が確定の行だけの一意インデックス） |
| InvoiceDate / DueDate | date |  |  | 請求日（仕訳の日付。2000-01-01〜今日、選んだ入荷の入荷日以降）／支払期日（請求日以降） |
| TaxRounding / AmountRounding | int |  |  | 確定時点の消費税・金額の端数処理 |
| Status | int |  |  | 1=確定、9=取消 |
| ProvisionalTaxAmount | decimal(18,0) |  |  | 突き合わせた入荷の、暫定の消費税の合計（消費税の差を出すための控え） |
| Note | nvarchar(200) | ○ |  | 備考 |
| JournalEntryId / CancelJournalEntryId | int（○）／ int（○） |  | FK → JournalEntries | 確定の仕訳（差がなければ空）／取消の仕訳（赤仕訳） |

| 列（SupplierInvoiceLines） | 型 | 説明 |
|---|---|---|
| SupplierInvoiceId, LineNo | int | 請求書と行番号（1〜100行） |
| ReceivingLineId／PurchaseReturnLineId／AccountId | int（○。FK） | 結びつけた入荷の明細／結びつけた仕入返品の明細／結びつかない行の費用の科目（3つのうち1つだけ。CHECK 制約）。返品の行は、数量・金額・暫定の金額をマイナスで持つ |
| ProductId | int（○。FK → Products） | 結びつく行の商品 |
| Description / Unit / ConversionQuantity | 入荷時点の値 | 品名・摘要、入荷した単位、換算数量 |
| Quantity / UnitPrice / TaxCategory / Amount | 請求書の値 | 請求数量（入荷した単位）、単価（税抜）、税区分、金額（税抜。入れなければ数量×単価を端数処理） |
| ProvisionalAmount | decimal(18,0) | 入荷のときの暫定の金額（差を出すための控え） |

#### PurchaseReturns（仕入返品）と PurchaseReturnLines

仕入先へ返して在庫から出す（Phase 3 PR6b）。番号は `RT` ＋数字8桁。金額は暫定の単価で、仕入先の赤伝を請求書で確定するまでは未仕入。登録した返品は変更できず、誤りは取り消して登録し直す。

| 列（PurchaseReturns） | 型 | NULL | キー | 説明 |
|---|---|---|---|---|
| ReturnNumber | nvarchar(10) |  |  | 返品番号（一意） |
| SupplierId / WarehouseId | int |  | FK | 仕入先／出庫元の倉庫 |
| ReturnDate | date |  |  | 返品日（在庫と仕訳の日付。2000-01-01〜今日） |
| TaxRounding / AmountRounding | int |  |  | 返品時点の消費税・金額の端数処理 |
| Status | int |  |  | 1=返品済、9=取消 |
| SupplierInvoiceId | int | ○ | FK → SupplierInvoices | 仕入を確定した請求書（空なら未仕入） |
| JournalEntryId / CancelJournalEntryId | int / int（○） |  | FK → JournalEntries | 返品の仕訳／取消の仕訳（赤仕訳） |

| 列（PurchaseReturnLines） | 型 | 説明 |
|---|---|---|
| PurchaseReturnId, LineNo | int | 返品と行番号（1〜50行） |
| ProductId | int（FK） | 商品 |
| ProductName / Unit / BaseUnit / ConversionQuantity | 返品時点の値 | 品名、返品した単位、基準単位、換算数量 |
| Quantity | decimal(18,2) | 返品した数量（返品した単位。0より大きい） |
| UnitPrice / TaxCategory / Amount | 暫定の値 | 暫定の単価（税抜）、税区分、金額（円。買掛金から減らす額） |
| IssuedAmount | decimal(18,0) | 在庫から出した評価額（円。出したときの平均単価で払い出した額。取消で、この額のまま戻す） |

一意制約：PurchaseReturns (ReturnNumber)、PurchaseReturnLines (PurchaseReturnId, LineNo)。CHECK 制約：数量>0、換算数量>0。

SupplierInvoiceTaxes は税率ごとの内訳（税区分、税率、税抜金額、消費税額、自社の計算額、請求書の額を入力したか）。一意制約：SupplierInvoices (InvoiceNumber)、SupplierInvoiceLines (SupplierInvoiceId, LineNo)、SupplierInvoiceTaxes (SupplierInvoiceId, TaxCategory)。

#### Warehouses（倉庫マスタ）

| 列 | 型 | NULL | キー | 説明 |
|---|---|---|---|---|
| Id | int |  | PK | 主キー |
| Code | nvarchar(10) |  |  | 倉庫コード |
| Name | nvarchar(50) |  |  | 倉庫名 |
| IsActive | bit |  |  | 有効（false は新しい伝票で選べない。会社の既定の倉庫は無効にできない） |

一意制約：(Code)

### 銀行・口座

#### BankBranches（銀行（支店）マスタ）

| 列 | 型 | NULL | キー | 説明 |
|---|---|---|---|---|
| Id | int |  | PK | 主キー |
| BankCode | nvarchar(4) |  |  | 銀行コード（数字4桁） |
| BankName | nvarchar(50) |  |  | 銀行名 |
| BranchCode | nvarchar(3) |  |  | 支店コード（数字3桁） |
| BranchName | nvarchar(50) |  |  | 支店名 |
| IsActive | bit |  |  | 有効（false は新しい口座で選べない） |

一意制約：(BankCode, BranchCode)。1支店1行（全国銀行協会のデータと同じ形）。

#### BankAccounts（自社の銀行口座マスタ）

| 列 | 型 | NULL | キー | 説明 |
|---|---|---|---|---|
| Id | int |  | PK | 主キー |
| Code | nvarchar(10) |  |  | 口座コード（社内での呼び名） |
| BankBranchId | int |  | FK → BankBranches | 銀行（支店） |
| DepositType | int |  |  | 預金の種別（1=普通、2=当座） |
| AccountNumber | nvarchar(7) |  |  | 口座番号（数字7桁以内） |
| HolderName | nvarchar(50) |  |  | 口座名義 |
| IsActive | bit |  |  | 有効（false は新しい入金で選べない） |

一意制約：(Code)、(BankBranchId, DepositType, AccountNumber)

### 商品

#### Products（商品マスタ）

| 列 | 型 | NULL | キー | 説明 |
|---|---|---|---|---|
| Id | int |  | PK | 主キー |
| Code | nvarchar(20) |  |  | 商品コード |
| Name | nvarchar(100) |  |  | 商品名 |
| UnitPrice | decimal(18,3) |  |  | 標準販売単価（`IsPriceTaxInclusive` が true なら税込） |
| IsPriceTaxInclusive | bit |  |  | 単価（標準単価と販売単位ごとの単価）が税込か（既定 false。標準・軽減の商品だけ true にできる。明細の「単価の基準」の初期値） |
| TaxCategory | int |  |  | 税区分（1=標準、2=軽減、3=輸出免税、4=不課税、9=非課税。商品は輸出免税を設定できない） |
| IsActive | bit |  |  | 有効（false は新規に選べない） |
| UnitId | int |  | FK → Units | 単位 |
| PrimaryUnitId | int | ○ |  | 主要単位（単位マスタの Id。受注・売上の入力で最初に選ばれる単位。空は基準単位。基準単位か ProductUnits の単位だけ） |
| StockUnitId | int | ○ |  | 在庫単位（単位マスタの Id。在庫一覧・受払簿で最初に見る単位。空は基準単位。在庫の数量そのものは、いつも基準単位） |
| InventoryControl | int |  |  | 在庫区分（1=管理しない、2=商品×倉庫、3=ロット。選べるのは 1・2） |
| InventoryValuation | int |  |  | 在庫の評価方法（1=移動平均法、2=先入先出法。選べるのは 1） |
| CostPrice | decimal(18,3) |  |  | 原価単価（基準単位あたり・税抜。画面・API に出すのは、機能「原価」の照会ができる利用者だけ） |
| CostUpdateMethod | int |  |  | 原価単価の更新方法（1=固定、2=最終仕入、3=移動平均、4=先入先出。選べるのは 1〜3。在庫を管理しない商品は 1 だけ） |

一意制約：(Code)

#### DepartmentAccessRules（部署の標準の権限（機能ごと））

| 列 | 型 | NULL | キー | 説明 |
|---|---|---|---|---|
| Id | int |  | PK | 主キー |
| DepartmentId | int |  | FK → Departments | 部署 |
| Feature | int |  |  | 機能（1=得意先・納入先、2=商品、3=単位・区分、4=部署・社員、5=休日、6=会社、7=受注、8=出荷・売上、9=請求、10=入金・銀行・口座、11=仕訳・元帳、12=勘定科目、13=権限設定、14=仕入先、15=倉庫、16=発注、17=入荷、18=仕入、19=在庫、20=棚卸、21=支払、22=原価、23=給与仕訳。14〜23 は部署の行がなければ禁止） |
| CanView | bit |  |  | 照会できる |
| CanEdit | bit |  |  | 登録・変更できる |
| CanCancel | bit |  |  | 取消（無効・削除・赤伝）できる |

一意制約：(DepartmentId, Feature)

#### EmployeeAccessRules（社員の権限の上書き（機能ごと））

| 列 | 型 | NULL | キー | 説明 |
|---|---|---|---|---|
| Id | int |  | PK | 主キー |
| EmployeeId | int |  | FK → Employees | 社員 |
| Feature | int |  |  | 機能（DepartmentAccessRules と同じ） |
| CanView | bit | ○ |  | 照会：空は部署に従う、1は許可、0は禁止 |
| CanEdit | bit | ○ |  | 登録・変更：空は部署に従う、1は許可、0は禁止 |
| CanCancel | bit | ○ |  | 取消：空は部署に従う、1は許可、0は禁止 |

一意制約：(EmployeeId, Feature)

#### ApiClients（連携用アカウント（外部のプログラムが API トークンで本体の API を呼ぶ身元））

| 列 | 型 | NULL | キー | 説明 |
|---|---|---|---|---|
| Id | int |  | PK | 主キー |
| Name | nvarchar(50) |  |  | 連携名（監査項目には api:連携名 と記録される） |
| TokenHash | char(64) |  |  | API トークンの SHA-256（16進）。トークンそのものは保存しない |
| TokenPrefix | varchar(8) |  |  | トークンの先頭部分（一覧での見分け用。認証には使えない） |
| ExpiresOn | date | ○ |  | 有効期限（この日の終わりまで。空は期限なし） |
| RevokedAt | datetime2 | ○ |  | 失効した日時（UTC。空は失効していない） |
| LastUsedAt | datetime2 | ○ |  | 最後に使われた日時（UTC。更新は1分に1回まで） |

一意制約：(Name)、(TokenHash)

#### ApiClientAccessRules（連携用アカウントの権限（機能ごと））

| 列 | 型 | NULL | キー | 説明 |
|---|---|---|---|---|
| Id | int |  | PK | 主キー |
| ApiClientId | int |  | FK → ApiClients | 連携用アカウント |
| Feature | int |  |  | 機能（DepartmentAccessRules と同じ。権限設定は付けられない） |
| CanView | bit |  |  | 照会できる |
| CanEdit | bit |  |  | 登録・変更できる |
| CanCancel | bit |  |  | 取消できる |

許可のない機能は行を持たない。一意制約：(ApiClientId, Feature)

#### ProductUnits（商品の販売単位（基準単位のほかの単位と換算数量））

| 列 | 型 | NULL | キー | 説明 |
|---|---|---|---|---|
| Id | int |  | PK | 主キー |
| ProductId | int |  | FK → Products | 商品 |
| UnitId | int |  | FK → Units | 単位 |
| ConversionQuantity | decimal(18,3) |  |  | 換算数量（この単位1つが基準単位いくつか） |
| UnitPrice | decimal(18,3) | ○ |  | この単位の単価（税抜）。空なら基準単価×換算数量 |
| PurchasePrice | decimal(18,3) | ○ |  | この単位の仕入単価（税抜）。空なら原価単価×換算数量。「原価」の照会権限がない利用者の保存では変えない |
| DisplayOrder | int |  |  | 表示順 |

一意制約：(ProductId, UnitId)

#### Units（単位マスタ）

| 列 | 型 | NULL | キー | 説明 |
|---|---|---|---|---|
| Id | int |  | PK | 主キー |
| Code | nvarchar(10) |  |  | コード |
| Name | nvarchar(10) |  |  | 名称 |
| IsActive | bit |  |  | 有効（false は新規に選べない） |

一意制約：(Code)

### 販売

#### SalesOrders（受注）

| 列 | 型 | NULL | キー | 説明 |
|---|---|---|---|---|
| Id | int |  | PK | 主キー |
| OrderNumber | nvarchar(10) |  |  | 受注番号 |
| CustomerId | int |  | FK → Customers | 得意先 |
| OrderDate | date |  |  | 受注日 |
| RequestedDeliveryDate | date | ○ |  | 希望納期 |
| Note | nvarchar(200) | ○ |  | 備考 |
| Status | int |  |  | 状態（1=受注、2=一部出荷、3=出荷済、9=取消） |
| DepartmentId | int | ○ | FK → Departments | 受注した時点の担当者の部署 |
| StaffEmployeeId | int | ○ | FK → Employees | 担当者 |
| WarehouseId | int | ○ | FK → Warehouses | 出荷元の倉庫（任意。出荷の画面の初期値。null は会社マスタの既定の倉庫） |
| DeliveryAddress | nvarchar(200) | ○ |  | 納入先住所（受注時点） |
| DeliveryDestinationId | int | ○ | FK → DeliveryDestinations | 納入先マスタ（直送先は null） |
| DeliveryName | nvarchar(100) | ○ |  | 納入先名（null=得意先に納入） |
| DeliveryPhone | nvarchar(20) | ○ |  | 納入先電話番号（受注時点） |
| DeliveryPostalCode | nvarchar(8) | ○ |  | 納入先郵便番号（受注時点） |
| AmountRounding | int |  |  | 受注時点の金額の端数処理（1=切捨、2=四捨五入、3=切上） |
| TaxRounding | int |  |  | 受注時点の消費税の端数処理（1=切捨、2=四捨五入、3=切上） |
| TaxUnit | int |  |  | 受注時点の消費税の計算単位（1=請求、2=伝票、3=明細） |
| IsExportTrade | bit |  |  | 輸出免税の取引か（受注時点。出荷の伝票に写す） |

一意制約：(OrderNumber)

#### SalesOrderLines（受注明細）

| 列 | 型 | NULL | キー | 説明 |
|---|---|---|---|---|
| Id | int |  | PK | 主キー |
| SalesOrderId | int |  | FK → SalesOrders | 受注 |
| LineNo | int |  |  | 行番号 |
| ProductId | int | ○ | FK → Products | 商品 |
| ProductName | nvarchar(100) |  |  | 受注時点の商品名 |
| Unit | nvarchar(10) |  |  | 受注した単位（数量と単価はこの単位） |
| Quantity | decimal(18,2) |  |  | 数量 |
| UnitPrice | decimal(18,3) |  |  | 受注時点の単価（税抜。IsTaxInclusive の行は税込） |
| IsTaxInclusive | bit |  |  | 単価が税込（内税）か（既定 false） |
| TaxCategory | int |  |  | 受注時点の税区分 |
| Amount | decimal(18,0) |  |  | 金額（円。数量×単価。内税の行は税込） |
| NetAmount | decimal(18,0) |  |  | 税抜金額（円。外税の行は Amount と同じ。内税の行は税の計算に合わせて決める） |
| ShippedQuantity | decimal(18,5) |  |  | 出荷済みの数量（基準単位） |
| Behavior | int |  |  | 区分の扱い（1=通常、2=値引き、3=サンプル、4=送料・手数料、5=諸口） |
| CategoryName | nvarchar(20) |  |  | 区分名（受注時点） |
| LostQuantity | decimal(18,5) |  |  | 失注にした数量（基準単位） |
| IsAmountOverridden | bit |  |  | 金額を直接変えた |
| BaseUnit | nvarchar(10) |  |  | 基準単位の名称 |
| ConversionQuantity | decimal(18,3) |  |  | 換算数量（受注した単位1つが基準単位いくつか） |

一意制約：(SalesOrderId, LineNo)

#### SalesOrderTaxAdjustments（受注の消費税の手入力）

| 列 | 型 | NULL | キー | 説明 |
|---|---|---|---|---|
| Id | int |  | PK | 主キー |
| SalesOrderId | int |  | FK → SalesOrders | 受注 |
| TaxCategory | int |  |  | 税区分（1=標準、2=軽減。消費税額を計算する区分だけ手入力できる） |
| TaxAmount | decimal(18,0) |  |  | 手入力した消費税額（円） |

一意制約：(SalesOrderId, TaxCategory)

#### SalesSlips（出荷・売上伝票）

| 列 | 型 | NULL | キー | 説明 |
|---|---|---|---|---|
| Id | int |  | PK | 主キー |
| SlipNumber | nvarchar(10) |  |  | 伝票番号 |
| SalesOrderId | int | ○ | FK → SalesOrders | 受注 |
| CustomerId | int |  | FK → Customers | 得意先 |
| BillingCustomerId | int |  | FK → Customers | 請求先（出荷時点） |
| ShipmentDate | date |  |  | 出荷日（赤伝は赤伝の日付） |
| SalesDate | date | ○ |  | 売上計上日（null=未計上） |
| RecognitionBasis | int |  |  | 計上基準（1=出荷日、2=検収、3=売上日（起票日）、4=納品日） |
| Status | int |  |  | 状態（1=未検収、2=売上計上、3=赤伝取消、9=出荷取消） |
| ReversalOfId | int | ○ | FK → SalesSlips | 赤伝の場合の元の伝票 |
| TaxUnit | int |  |  | 消費税の計算単位（受注時点） |
| IsExportTrade | bit |  |  | 輸出免税の取引か（登録時点。出荷は受注の値。赤伝・訂正は元の伝票の値） |
| TaxRounding | int |  |  | 消費税の端数処理（受注時点） |
| AmountRounding | int |  |  | 金額の端数処理（受注時点） |
| StaffEmployeeId | int | ○ | FK → Employees | 担当者 |
| DepartmentId | int | ○ | FK → Departments | 担当者の部署 |
| DeliveryName | nvarchar(100) | ○ |  | 納入先名（null=得意先に納入） |
| DeliveryPostalCode | nvarchar(8) | ○ |  | 納入先郵便番号（受注時点） |
| DeliveryAddress | nvarchar(200) | ○ |  | 納入先住所（受注時点） |
| DeliveryPhone | nvarchar(20) | ○ |  | 納入先電話番号（受注時点） |
| Note | nvarchar(200) | ○ |  | 備考 |
| AmountExcludingTax | decimal(18,0) |  |  | 税抜金額（円） |
| TaxAmount | decimal(18,0) |  |  | 消費税（円） |
| JournalEntryId | int | ○ | FK → JournalEntries | 売上の仕訳 |
| CostJournalEntryId | int | ○ | FK → JournalEntries | 売上原価の仕訳（借方 売上原価／貸方 商品。売上の仕訳とは別。在庫を払い出していない・原価が0の伝票は null。赤伝は赤仕訳、訂正後の伝票は新しい仕訳） |
| WarehouseId | int | ○ | FK → Warehouses | 出荷元の倉庫（在庫管理の商品を出荷した伝票だけ。赤伝・訂正後の伝票は元と同じ） |
| InvoiceId | int | ○ | FK → Invoices | 請求した請求書（null=未請求） |
| IsCashSale | bit |  |  | 現金売り（現金の得意先の売上。請求日を付けず、売上と同時に現金の入金を登録する） |
| BillingDate | date | ○ |  | 請求日（締めの対象を決める。現金売りは null） |
| DeliveryDate | date |  |  | 納品日 |
| IssueDate | date |  |  | 起票日 |
| CorrectionOfId | int | ○ | FK → SalesSlips | 訂正後の伝票の場合の元の伝票 |
| PrintSnapshot | nvarchar(max) | ○ |  | 出荷した時点の、納品書に印字するマスタの内容（JSON） |

一意制約：(JournalEntryId)、(CostJournalEntryId)、(ReversalOfId)、(SlipNumber)

#### SalesSlipLines（出荷・売上明細）

| 列 | 型 | NULL | キー | 説明 |
|---|---|---|---|---|
| Id | int |  | PK | 主キー |
| SalesSlipId | int |  | FK → SalesSlips | 出荷・売上伝票 |
| LineNo | int |  |  | 行番号 |
| OrderLineNo | int |  |  | 出荷元の受注の行番号 |
| ProductId | int | ○ | FK → Products | 商品 |
| ProductName | nvarchar(100) |  |  | 出荷時点の商品名 |
| Unit | nvarchar(10) |  |  | 単位名 |
| Quantity | decimal(18,5) |  |  | 数量（赤伝はマイナス） |
| UnitPrice | decimal(18,3) |  |  | 単価（税抜。IsTaxInclusive の行は税込） |
| IsTaxInclusive | bit |  |  | 単価が税込（内税）か（既定 false。課税の区分の行だけ true にできる） |
| TaxCategory | int |  |  | 税区分（1=標準、2=軽減、3=輸出免税、4=不課税、9=非課税。商品は輸出免税を設定できない） |
| Amount | decimal(18,0) |  |  | 金額（円。数量×単価。内税の行は税込） |
| NetAmount | decimal(18,0) |  |  | 税抜金額（円。外税の行は Amount と同じ。内税の行は税率ごとの合計が伝票の税抜金額に合うように決める） |
| CostAmount | decimal(18,0) | ○ |  | 原価（円）。在庫管理の商品の行は、払い出した在庫の評価額。在庫に戻した返品の行は、戻した評価額のマイナス（赤伝は符号が逆）。原価のない行（廃棄した返品を含む）は null |
| CostKind | int | ○ |  | 原価の種類（1=在庫の払出原価。null=原価なし） |
| Behavior | int |  |  | 区分の扱い（1=通常、2=値引き、3=サンプル、4=送料・手数料、5=諸口、6=返品、7=割戻し、8=金額調整、9=消費税調整） |
| CategoryName | nvarchar(20) |  |  | 区分名 |
| IsAmountOverridden | bit |  |  | 金額を直接変えた |
| RelatedSlipNumber | nvarchar(10) | ○ |  | 調整する元の伝票番号 |
| TaxDelta | decimal(18,0) |  |  | 消費税調整の行で加減する消費税（円） |
| BaseUnit | nvarchar(10) |  |  | 基準単位の名称 |
| ConversionQuantity | decimal(18,3) |  |  | 換算数量（伝票の単位1つが基準単位いくつか） |

一意制約：(SalesSlipId, LineNo)

#### SalesSlipTaxes（出荷・売上の税率ごとの消費税）

| 列 | 型 | NULL | キー | 説明 |
|---|---|---|---|---|
| Id | int |  | PK | 主キー |
| SalesSlipId | int |  | FK → SalesSlips | 出荷・売上伝票 |
| TaxCategory | int |  |  | 税区分 |
| TaxRate | decimal(5,4) |  |  | 税率（0.1=10%） |
| AmountExcludingTax | decimal(18,0) |  |  | その税率の税抜金額（円。外税の金額＋内税の税込金額−内税に含まれる消費税） |
| InclusiveAmount | decimal(18,0) |  |  | その税率の内税の明細の税込金額の合計（内税がなければ0） |
| IncludedTaxAmount | decimal(18,0) |  |  | その税率の内税の明細に含まれる消費税（内税がなければ0） |
| TaxAmount | decimal(18,0) |  |  | 消費税額（円） |
| IsAdjusted | bit |  |  | 消費税を手入力した |
| AdjustmentAmount | decimal(18,0) |  |  | 消費税のうち、消費税調整の行の額 |

一意制約：(SalesSlipId, TaxCategory)

### 請求・入金

#### Invoices（請求書）

| 列 | 型 | NULL | キー | 説明 |
|---|---|---|---|---|
| Id | int |  | PK | 主キー |
| InvoiceNumber | nvarchar(10) |  |  | 請求番号 |
| CustomerId | int |  | FK → Customers | 請求先 |
| ClosingDate | date |  |  | 締日 |
| PeriodFrom | date | ○ |  | 締め期間の開始日（null=初回） |
| DueDate | date |  |  | 入金予定日 |
| IsPerTransaction | bit |  |  | 都度締め |
| Status | int |  |  | 状態（1=発行、9=締め取消） |
| PreviousAmount | decimal(18,0) |  |  | 前回請求額 |
| ReceiptAmount | decimal(18,0) |  |  | 入金額 |
| SalesAmount | decimal(18,0) |  |  | 今回売上額（税抜） |
| TaxAmount | decimal(18,0) |  |  | 今回の消費税 |
| TaxAdjustment | decimal(18,0) |  |  | 消費税の調整額（請求単位の消費税と伝票の合計との差） |
| IncludedTaxAdjustment | decimal(18,0) |  |  | 調整額のうち、内税に含まれる消費税の差（売上と仮受消費税の間で動かす分） |
| TaxBasis | int |  |  | 消費税の根拠（1=請求単位、2=伝票単位、3=その他） |
| MigrationFrom | date | ○ |  | 移行前の期間の開始日（開始残高を載せた請求書だけ） |
| MigrationTo | date | ○ |  | 移行前の期間の終了日 |
| MigrationSales | decimal(18,0) |  |  | 移行前の売上（税込。今回売上額に含む） |
| MigrationReceipts | decimal(18,0) |  |  | 移行前の入金（入金額に含む） |
| JournalEntryId | int | ○ | FK → JournalEntries | 消費税の調整仕訳 |
| CancelJournalEntryId | int | ○ | FK → JournalEntries | 締め取消の赤仕訳 |
| PrintSnapshot | nvarchar(max) | ○ |  | 締めた時点の、請求書に印字するマスタの内容（JSON） |

一意制約：(CancelJournalEntryId)、(InvoiceNumber)、(JournalEntryId)、(CustomerId, ClosingDate)（状態が「発行」で、都度締めでないものだけ。取り消した請求書と都度締めは除く）

#### InvoiceTaxes（請求書の税率ごとの消費税）

| 列 | 型 | NULL | キー | 説明 |
|---|---|---|---|---|
| Id | int |  | PK | 主キー |
| InvoiceId | int |  | FK → Invoices | 請求書 |
| TaxCategory | int |  |  | 税区分 |
| TaxRate | decimal(5,4) |  |  | 税率（0.1=10%） |
| AmountExcludingTax | decimal(18,0) |  |  | その税率の税抜金額（円） |
| InclusiveAmount | decimal(18,0) |  |  | その税率の内税の明細の税込金額の合計（内税がなければ0） |
| IncludedTaxAmount | decimal(18,0) |  |  | その税率の内税の明細に含まれる消費税（内税がなければ0） |
| TaxAmount | decimal(18,0) |  |  | 消費税額（円） |

一意制約：(InvoiceId, TaxCategory, TaxRate)

#### OpeningBalances（得意先の開始残高）

| 列 | 型 | NULL | キー | 説明 |
|---|---|---|---|---|
| Id | int |  | PK | 主キー |
| CustomerId | int |  | FK → Customers | 請求先 |
| ClosingDate | date |  |  | 基準日（前のシステムで最後に締めた日） |
| CutoverDate | date |  |  | 切替日（月末） |
| BillingBalance | decimal(18,0) |  |  | 請求残高 |
| ReceivedAfterClosing | decimal(18,0) |  |  | 基準日の翌日から切替日までの入金 |
| MonthEndBalance | decimal(18,0) |  |  | 月末残高 |
| Status | int |  |  | 状態（1=有効、9=取消） |
| JournalEntryId | int | ○ | FK → JournalEntries | 開始残高の仕訳 |
| CancelJournalEntryId | int | ○ | FK → JournalEntries | 取消の赤仕訳 |

一意制約：(CancelJournalEntryId)、(JournalEntryId)、(CustomerId)（状態が「有効」のものだけ）

#### AllowanceProvisions（貸倒引当金の設定）

| 列 | 型 | NULL | キー | 説明 |
|---|---|---|---|---|
| Id | int |  | PK | 主キー |
| AsOfDate | date |  |  | 対象の月末 |
| RateCurrent | decimal(5,2) |  |  | 当月の率（%） |
| RateOneMonth | decimal(5,2) |  |  | 1か月前の率（%） |
| RateTwoMonths | decimal(5,2) |  |  | 2か月前の率（%） |
| RateThreeMonthsOrMore | decimal(5,2) |  |  | 3か月以上前の率（%） |
| TargetCurrent | decimal(18,0) |  |  | 当月の対象の売掛金 |
| TargetOneMonth | decimal(18,0) |  |  | 1か月前の対象の売掛金 |
| TargetTwoMonths | decimal(18,0) |  |  | 2か月前の対象の売掛金 |
| TargetThreeMonthsOrMore | decimal(18,0) |  |  | 3か月以上前の対象の売掛金 |
| RequiredAmount | decimal(18,0) |  |  | 必要額 |
| BalanceBefore | decimal(18,0) |  |  | 設定前の貸倒引当金の残高 |
| Adjustment | decimal(18,0) |  |  | 差額（プラスは繰入、マイナスは戻入） |
| Status | int |  |  | 状態（1=有効、9=取消） |
| JournalEntryId | int | ○ | FK → JournalEntries | 設定の仕訳 |
| CancelJournalEntryId | int | ○ | FK → JournalEntries | 取消の赤仕訳 |

一意制約：(CancelJournalEntryId)、(JournalEntryId)、(AsOfDate)（状態が「有効」のものだけ）

#### InventoryOpenings（開始在庫の伝票）

| 列 | 型 | NULL | キー | 説明 |
|---|---|---|---|---|
| Id | int |  | PK | 主キー |
| OpeningNumber | nvarchar(10) |  |  | 伝票番号（`IO` ＋数字8桁） |
| WarehouseId | int |  | FK → Warehouses | 倉庫（1伝票1倉庫） |
| OpeningDate | date |  |  | 基準日（この日付で受払と仕訳を作る） |
| TotalAmount | decimal(18,0) |  |  | 評価額の合計 |
| Note | nvarchar(200) | ○ |  | 備考 |
| Status | int |  |  | 状態（1=有効、2=取消） |
| JournalEntryId | int | ○ | FK → JournalEntries | 開始残高の仕訳（借方：商品／貸方：開始残高） |
| CancelJournalEntryId | int | ○ | FK → JournalEntries | 取消の赤仕訳 |
| RowVersion | rowversion |  |  | 排他制御 |

一意制約：(OpeningNumber)、(JournalEntryId)、(CancelJournalEntryId)

#### InventoryOpeningLines（開始在庫の明細）

商品、数量（基準単位、decimal(18,5)）、評価額（円。単価は持たない）。1伝票に最大1,000行（画面の登録は100行まで。CSV の取り込みは1,000行まで）、同じ商品は2行にできない。

#### InventoryBalances（在庫）

商品×倉庫×ロット（ロットなしは 0）ごとの数量と評価額。一意制約：(ProductId, WarehouseId, LotId)。CHECK 制約：数量・評価額は 0 以上、数量が 0 なら評価額も 0。更新は生 SQL（`UPDATE … WITH (UPDLOCK, SERIALIZABLE)`、行がなければ `INSERT`）で、受払と同じトランザクションの中で行う。

#### InventoryMovements（受払）

在庫の増減の履歴（追記のみ）。日付、商品、倉庫、ロット、種類（開始在庫・開始在庫の取消）、数量（±）、金額（±）、元の伝票番号と行。

索引：(ProductId, MovementDate, Id) に WarehouseId・Quantity・Amount を含める（受払簿が、商品ごとに日付と登録の順で読み、前残と残を積み上げるため。測定は [08-purchasing-inventory.md](08-purchasing-inventory.md) の「測定の結果」）、(DocumentNumber)。

#### AllowanceOpeningBalances（貸倒引当金の開始残高）

| 列 | 型 | NULL | キー | 説明 |
|---|---|---|---|---|
| Id | int |  | PK | 主キー |
| CutoverDate | date |  |  | 切替日（月末） |
| Amount | decimal(18,0) |  |  | 引き継ぐ貸倒引当金の残高 |
| Status | int |  |  | 状態（1=有効、9=取消） |
| JournalEntryId | int | ○ | FK → JournalEntries | 開始残高の仕訳 |
| CancelJournalEntryId | int | ○ | FK → JournalEntries | 取消の赤仕訳 |

一意制約：(CancelJournalEntryId)、(JournalEntryId)、(Status)（状態が「有効」のものだけ。有効な開始残高は1件）

#### Receipts（入金）

| 列 | 型 | NULL | キー | 説明 |
|---|---|---|---|---|
| Id | int |  | PK | 主キー |
| ReceiptNumber | nvarchar(10) |  |  | 入金番号 |
| CustomerId | int |  | FK → Customers | 請求先 |
| ReceiptDate | date |  |  | 入金日 |
| Note | nvarchar(200) | ○ |  | 備考 |
| ReversalOfId | int | ○ | FK → Receipts | 取消の場合の元の入金 |
| IsReversed | bit |  |  | 取り消された |
| InvoiceId | int | ○ | FK → Invoices | この入金を載せた請求書 |
| JournalEntryId | int | ○ | FK → JournalEntries | 入金の仕訳 |
| SalesSlipId | int | ○ | FK → SalesSlips | 現金売りの売上伝票（売上と同時に登録した入金。手で登録した入金は null） |
| Total | decimal(18,0) |  |  | 消し込む売掛金の合計（取消はマイナス） |

一意制約：(JournalEntryId)、(ReceiptNumber)、(ReversalOfId)

#### UnmatchedReceipts（未消込の入金）

入金消込のバッチが、自動で登録できなかった銀行の入金を預けておく表。画面で人が確定すると、通常の入金（Receipts）になる。

| 列 | 型 | NULL | キー | 説明 |
|---|---|---|---|---|
| Id | int |  | PK | 主キー |
| SubmissionToken | uniqueidentifier |  |  | 送信番号（入金明細1行ごとの固定の番号。確定のとき、入金の送信番号にも使う） |
| Source | nvarchar(100) |  |  | 取込元の識別（銀行・口座・ファイル） |
| LineNo | int |  |  | 取込元のファイルの行番号 |
| ReceiptDate | date |  |  | 入金日 |
| Amount | decimal(18,0) |  |  | 入金額 |
| PayerName | nvarchar(100) |  |  | 振込人名（銀行の明細のとおり） |
| NormalizedName | nvarchar(100) |  |  | 正規化した振込人名 |
| CandidateCustomerId | int | ○ | FK → Customers | 候補の請求先（特定できなければ空） |
| BankAccountId | int | ○ | FK → BankAccounts | 入金先の自社の銀行口座 |
| Reason | nvarchar(200) |  |  | 預けた理由 |
| Status | int |  |  | 状態（1=未確定、2=確定、3=却下） |
| ReceiptId | int | ○ | FK → Receipts | 確定して登録した入金 |
| ProcessedAt / ProcessedBy | datetime2 / nvarchar(256) | ○ |  | 確定・却下した日時（UTC）とユーザー |
| Note | nvarchar(200) | ○ |  | 却下の理由 |

一意制約：(SubmissionToken)、(ReceiptId)（NULL を除く。1件の入金に、確定した預かりは1件）。索引：(Status, ReceiptDate)

#### CustomerPayerAliases（振込名義）

人が確定した「この振込人名は、この請求先」の組。入金消込のバッチが、請求先の特定に使う（`GET /api/billing-customers` の `aliases`）。

| 列 | 型 | NULL | キー | 説明 |
|---|---|---|---|---|
| Id | int |  | PK | 主キー |
| CustomerId | int |  | FK → Customers | 請求先 |
| PayerName | nvarchar(100) |  |  | 振込人名（銀行の明細のとおり。表示用） |
| NormalizedName | nvarchar(100) |  |  | 正規化した振込人名（バッチが比べる名前。預かった行のものをそのまま使う） |

一意制約：(NormalizedName)（バッチは正規化した名前で比べるので、正規化した名前が同じ別の請求先は覚えられない）。索引：(CustomerId)

#### ReceiptLines（入金明細）

| 列 | 型 | NULL | キー | 説明 |
|---|---|---|---|---|
| Id | int |  | PK | 主キー |
| ReceiptId | int |  | FK → Receipts | 入金 |
| LineNo | int |  |  | 行番号 |
| Behavior | int |  |  | 扱い（11=現金、12=振込、13=小切手、14=手形、15=電子記録債権、16=相殺、17=手数料、18=値引き、19=売上割引、20=差額、21=前受金充当、22=貸倒れ） |
| CategoryName | nvarchar(20) |  |  | 区分名 |
| Amount | decimal(18,0) |  |  | 消し込む金額（取消はマイナス） |
| TaxCategory | int | ○ |  | 値引き・売上割引・貸倒れの税区分 |
| TaxAmount | decimal(18,0) |  |  | 金額に含まれる消費税 |
| OccurredOn | date | ○ |  | 貸倒れにした売掛金の発生日（貸倒れのみ） |
| BankAccountId | int | ○ | FK → BankAccounts | 振込先の自社の銀行口座（振込のみ。それ以前の入金は空で、普通預金） |
| SupplierId | int | ○ | FK → Suppliers | 相殺する買掛金の仕入先（相殺のみ。必須。仕訳の買掛金の行の補助になる。Phase 3 PR2b より前の相殺は空） |
| Note | nvarchar(100) | ○ |  | 摘要 |

一意制約：(ReceiptId, LineNo)

### 区分

#### LineCategories（明細の区分マスタ）

| 列 | 型 | NULL | キー | 説明 |
|---|---|---|---|---|
| Id | int |  | PK | 主キー |
| SlipKind | int |  |  | 伝票（1=受注、2=売上、3=入金） |
| Code | nvarchar(10) |  |  | コード |
| Name | nvarchar(20) |  |  | 区分名 |
| Behavior | int |  |  | 扱い（1=通常、2=値引き、3=サンプル、4=送料・手数料、5=諸口、6=返品、7=割戻し、8=金額調整、9=消費税調整、11〜21=入金の扱い） |
| IsActive | bit |  |  | 有効（false は新規に選べない） |

一意制約：(SlipKind, Code)

### 会計

#### Accounts（勘定科目マスタ）

| 列 | 型 | NULL | キー | 説明 |
|---|---|---|---|---|
| Id | int |  | PK | 主キー |
| Code | nvarchar(10) |  |  | コード |
| Name | nvarchar(50) |  |  | 名称 |
| Category | int |  |  | 区分（1=資産、2=負債、3=純資産、4=収益、5=費用） |
| IsContra | bit |  |  | 評価勘定（通常残高が逆） |
| IsSystem | bit |  |  | 仕訳の自動生成で使う科目 |
| DisplayOrder | int |  |  | 表示順 |

一意制約：(Code)

#### JournalEntries（仕訳）

| 列 | 型 | NULL | キー | 説明 |
|---|---|---|---|---|
| Id | int |  | PK | 主キー |
| SourceType | int |  |  | 仕訳の種別（1=売上、2=入金、3=締めの調整、4=開始残高、5=引当金の開始残高、6=引当金の繰入・戻入、7=開始在庫、8=入荷、9=売上原価、10=給与）。取消の赤仕訳は元と同じ種別 |
| EntryNumber | nvarchar(10) |  |  | 仕訳番号 |
| EntryDate | date |  |  | 仕訳の日付 |
| Description | nvarchar(200) |  |  | 摘要 |

一意制約：(EntryNumber)

#### JournalLines（仕訳明細）

| 列 | 型 | NULL | キー | 説明 |
|---|---|---|---|---|
| Id | int |  | PK | 主キー |
| JournalEntryId | int |  | FK → JournalEntries | 仕訳 |
| LineNo | int |  |  | 行番号 |
| AccountId | int |  | FK → Accounts | 勘定科目 |
| Debit | decimal(18,0) |  |  | 借方金額（赤仕訳はマイナス） |
| Credit | decimal(18,0) |  |  | 貸方金額（赤仕訳はマイナス） |
| CustomerId | int | ○ | FK → Customers | 補助（得意先） |
| SupplierId | int | ○ | FK → Suppliers | 補助（仕入先。買掛金などの相手先）。参照先は Suppliers（参照の確認 SQL の対象。月次残高は仕訳から作る集計で、仕入先との関係をモデルに作らないので対象外）。得意先とは同時に持たない |

一意制約：(JournalEntryId, LineNo)

CHECK 制約：借方・貸方のどちらか一方が0、得意先・仕入先は NULL か 1以上（月次残高は補助なしを 0 で持つので、0 が入ると補助なしの行と混ざるのを防ぐ）、得意先と仕入先は同時に持たない（`CK_JournalLines_OneSubledger`。月次残高のキーが一意に決まる）。

#### MonthlyBalances（月次残高）【書き込み・読み取り・残高再計算とも実装済み】

前期繰越・月末残高を、過去全期間の仕訳を足し上げずに求めるための集計。**仕訳が正**で、この表は仕訳から作れる（作り直せる）読み取り用のもの。名前は月次残高だが、持つのは月ごとの借方計・貸方計で、残高そのものは持たない。繰越は「その月より前の行の合計」で求める。

| 列 | 型 | NULL | キー | 説明 |
|---|---|---|---|---|
| Id | int |  | PK | 主キー |
| MonthStart | date |  |  | 月の初日（仕訳の日付が属する月） |
| AccountId | int |  | FK → Accounts | 勘定科目（参照の確認 SQL の対象。一意索引の先頭列が兼ねるので、索引は増えない） |
| CustomerId | int |  | 論理 | 補助（得意先）。補助のない行は 0。**EF のモデルには、得意先との関係を作らない**（0 が参照切れに見えるのと、外部キーの列に自動で付く索引を増やさないため。参照の確認 SQL の対象外） |
| SupplierId | int |  | 論理 | 補助（仕入先）。補助のない行は 0。得意先と同じ理由でモデルに関係を作らない。得意先と同時には持たない（`CK_MonthlyBalances_OneSubledger`） |
| Debit | decimal(18,0) |  |  | その月の借方の合計（赤仕訳のマイナスを含めた純額） |
| Credit | decimal(18,0) |  |  | その月の貸方の合計（同上） |

- 補助を NULL にしない理由：一意制約と「あれば加算、なければ追加」の文が単純になる（NULL を許す列の一意索引には、EF が `IS NOT NULL` の条件を自動で付けるため）。
- 一意制約：(AccountId, CustomerId, SupplierId, MonthStart)。得意先の問い合わせは、先頭2列（科目・得意先）で絞るので、仕入先の列が間に入っても同じ索引で読める（仕入先の行は得意先が0なので、得意先を指定した問い合わせには入らない）。**クラスター化索引にする**（主キーの Id は非クラスター）。得意先ごとの残高も、科目全体の合計（試算表）も、この索引の順に読むだけで、Debit・Credit も同じ行にあるので、キー参照が起きない。月の範囲だけで絞る問い合わせで読み取りが多いときだけ、(MonthStart, AccountId) の索引を足す（実測してから決める）。
- CHECK 制約：`DAY(MonthStart) = 1`（月の初日だけ）、得意先と仕入先は同時に持たない。
- SupplierId の DB の既定値 0 は、意図して残している（マイグレーションで列を足したときにできる。配置の途中で古いアプリが仕入先の列を知らずに INSERT しても通る）。今後は、仕入先を書き忘れた生の INSERT も黙って 0（補助なし）になるので、SQL で行を入れるときは列を明示する。
- 一意索引の根拠（先頭2列で絞れる）は、索引の構造からの推論で、仕入先の行が増えた状態での実行計画は未測定。
- 作成者・更新者・行バージョンは持たない。更新は「列の値を足す」だけで（楽観ロックは使わない）、利用者の操作の記録は仕訳に残る。
- 行は、その月に仕訳がある（科目、補助）の組だけ（仕訳のない月の行は作らない）。得意先1社あたりの行数は、月数程度（数十行）。
- 実装：`MonthlyBalance`（Domain）、`MonthlyBalanceConfiguration`、マイグレーション `AddMonthlyBalances`（表の作成と、既存の仕訳からの作成）、`AddSupplierSubledger`（仕入先の列・制約の追加と一意索引の作り直し。既存の行は仕入先 0。Down は、列を消したあとに月次残高を仕訳から作り直す。仕訳明細の仕入先の値は失われる）。照合は `docs/sql/check-monthly-balances.sql`。
- 更新と求め方は [05-business-rules.md](05-business-rules.md) の「月次残高」、仕組みは [06-architecture.md](06-architecture.md) の「月次残高の更新」。
- **測定（60万伝票・120万仕訳明細・得意先5,000社・5年分。ローカルの SQL Server、2回目の実行）：** 月次残高は約7.6万行になり、既存の仕訳から作る移行は約3秒。照合 SQL は約1.4秒で、差は0行。残高再計算の作り直し（排他ロック→全部消す→仕訳から入れ直す、1トランザクション）は約2.0〜2.4秒（3回）。作り直しの間、仕訳を含む保存は待たされ、読み取りは（RCSI が有効なら）作り直し前の値が見える。結果が変わらないことは、仕訳から直接求めた値との比較テストで確かめている。

| 問い合わせ | 仕訳を足し上げる（旧） | 月次残高を使う（新） |
|---|---|---|
| 得意先1社の残高（全期間） | 1,210ページ（約3 ms） | 5ページ（1 ms未満） |
| 請求先の候補（残高が0でない得意先を相関サブクエリで探す。5,000社） | 約555万ページ（2,684 ms） | 約2.6万ページ（32 ms） |
| 前月末残高・前期繰越（全得意先、月の初日より前） | 7,897ページ（544 ms） | 565ページ（28 ms） |
| 前期繰越（全得意先、月の途中の日付より前） | 7,907ページ（569 ms） | 7,583ページ（158 ms） |
| 試算表（期首〜期間の3つの合計、期間が期首の月から始まる） | 278,481ページ（796 ms） | 1,114ページ（15 ms） |
| 試算表（期間が期首から離れている） | 756,481ページ（1,104 ms） | 15,716ページ（219 ms） |
| 売掛金年齢表（月末まで） | 8,135ページ（792 ms） | 566ページ（126 ms） |
| 貸倒引当金の残高（月の途中の日付まで） | 8,130ページ（663 ms） | 563ページ（13 ms） |

  - 月の途中の日付で区切る問い合わせは、その月の仕訳（この規模で約1万件）を読むので、ページ数はあまり減らない（時間は約1/4）。月の初日で区切る問い合わせ（残高一覧の前月末、期首）は、月次残高だけで求まり、読む量が大きく減る。
  - 旧方式で全得意先の前期繰越を求めると、仕訳明細（約7,000ページ）を全部読む計画になり、合計は約7,900ページ。設計時に書いた「約11万ページ」（索引の実験）は、別の問い合わせの形での測定で、今回は同じ値を再現していない。どちらも、読む量が仕訳の件数に比例して増え、索引では絞れない点は同じ。差が大きいのは、相関サブクエリ（得意先ごと。仕訳を得意先の数だけ引く）と試算表（全科目を足す）。
  - 月の途中の日付で区切る問い合わせの新方式（約7,600ページ）は、その月の仕訳（約1万件）の明細を引くより、仕訳明細を全部走査するほうが安いと SQL Server が判断した結果。仕訳が増えて表が大きくなれば、その月の分だけをキーで引く計画に変わる想定（まだ確かめていない）。
  - 測定は、`docs/sql/generate-probe-data.sql`（60万伝票のデータを作る。空のデータベースに最新のマイグレーションの1つ前まで適用してから流す）、マイグレーション `AddMonthlyBalances` の適用（移行時間）、`docs/sql/probe-monthly-balances.sql`（旧・新の問い合わせを `SET STATISTICS IO` つきで流す）で再現できる。表の数字は、アプリの問い合わせ（EF が作る SQL）で測ったもので、probe の SQL は同じ形に手で書いたもの（ページ数は近い値になる）。
  - **既知の制限：** 得意先元帳は1科目しか使わないので、月次残高をその科目だけ読む（繰越利益剰余金の元帳だけは、損益科目の前年までの合計が要るので全科目を読む）。月次残高を読む帳票は、READ_COMMITTED_SNAPSHOT が無効な環境では、書き込み中の行と同時に読むと、1回の問い合わせの中で借方と貸方が別の時点の値になることがある（試算表が一時的に貸借不一致に見える）。Azure SQL は既定で有効。ローカルの LocalDB は無効なので、手元で試算表が一瞬ずれて見えることがある。
  - `ExecuteUpdate`/`ExecuteDelete` で月次残高を直接変える経路は、保存時のチェックを通らない（既存の他のテーブルと同じ）。照合 SQL で見つける。
  - **保存1件あたり（仕訳1＋明細2、ランダムな月に300件）：** 全体で約7.2 ms、うち月次残高の更新（UPDATE を2文）は約0.3 ms。同時登録での待ち・一括の請求締め・実運用の分離レベルでの待ちは、まだ測っていない。

### 送信の記録

#### SubmissionRecords（登録の送信の記録（二重登録の防止））

| 列 | 型 | NULL | キー | 説明 |
|---|---|---|---|---|
| Id | int |  | PK | 主キー |
| Token | uniqueidentifier |  |  | 登録画面ごとの送信番号 |
| Kind | int |  |  | 種類（1=受注、2=出荷・売上、3=入金） |
| DocumentNumber | nvarchar(20) |  |  | 登録した伝票の番号（外部キーは張らない） |

一意制約：(Token)。登録画面を開くたびに送信番号を発行し、伝票と同じ保存で記録する。同じ番号の2回目の送信は、登録せずに、登録済みの伝票を返す。

#### PayrollPostings（勤怠システムから送られた給与・預り金の仕訳の記録）

勤怠システム（Java）が API で送る、給与の支給・会社負担・預り金の納付の仕訳の記録（J6）。送信番号で二重登録を防ぎ、同じ月の給与を二重に計上しない。

| 列 | 型 | NULL | キー | 説明 |
|---|---|---|---|---|
| Id | int |  | PK | 主キー |
| Token | uniqueidentifier |  |  | 勤怠システムが付けた送信番号 |
| Kind | int |  |  | 種類（1=給与の支給、2=預り金の納付） |
| Signature | nvarchar(300) |  |  | 送信の内容を表す文字列（同じ送信番号で内容が違う再送を見分ける） |
| PayrollMonth | date | ○ |  | 対象月の初日（給与のみ） |
| PostingDate | date |  |  | 仕訳の日付（給与は支給日、納付は納付日） |
| Status | int |  |  | 状態（1=有効、9=取消） |
| JournalEntryId | int | ○ | FK → JournalEntries | 主な仕訳（給与は支給の仕訳、納付は納付の仕訳） |
| EmployerJournalEntryId | int | ○ | FK → JournalEntries | 会社負担の仕訳（給与のみ。会社負担が 0 円なら null） |
| CancelJournalEntryId | int | ○ | FK → JournalEntries | 主な仕訳の取消の赤仕訳 |
| CancelEmployerJournalEntryId | int | ○ | FK → JournalEntries | 会社負担の仕訳の取消の赤仕訳 |

一意制約：(Token)、(CancelEmployerJournalEntryId)、(CancelJournalEntryId)、(EmployerJournalEntryId)、(JournalEntryId)、(PayrollMonth)（種類が給与で状態が有効のものだけ。同じ月の給与は、取り消されていない記録を1つだけ）。外部キーは、他の業務テーブルと同じく**DB の制約を作らず、論理的な関係**として示す（参照の確認 SQL の対象）。

