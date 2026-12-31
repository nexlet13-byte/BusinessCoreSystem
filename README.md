# 基幹業務システム（販売・購買・在庫・原価管理）

[![CI](https://github.com/nexlet13-byte/BusinessCoreSystem/actions/workflows/ci-cd.yml/badge.svg)](https://github.com/nexlet13-byte/BusinessCoreSystem/actions/workflows/ci-cd.yml)

日商簿記の学習内容を、**動く業務システム**として実装しているポートフォリオです。
画面の CRUD だけでなく、**会計として正しいこと**（消費税の端数処理、適格請求書の要件、締め処理、仕訳の自動生成）を、コードとテストで示すことを目標にしています。

- 技術：ASP.NET Core MVC (.NET 10 LTS) / EF Core / SQL Server / xUnit / Playwright / Testcontainers / GitHub Actions
- 規模：単体テスト 524 件、結合テスト 1032 件（本物の SQL Server で、画面の送信から DB まで）、ブラウザテスト 46 件（画面の JavaScript の動き）、Python ツールのテスト 130 件、Go ツールのテスト 89 件、ダッシュボード（TypeScript）のテスト 77 件
- デモ：公開サイトはありません。[手元で起動](#ローカルで動かす)すると、ログイン画面の「デモユーザーでログイン」ボタンで、パスワードなしで試せます。

## 特徴

- **会計として正しい**：適格請求書の端数処理（1請求書・税率ごとに1回）、締日と入金予定日、繰越方式の請求。売上・入金の仕訳を自動で作り、貸借を一致させます。
- **訂正は赤黒処理**：確定した伝票は消さず、赤伝と訂正後の伝票で直します。監査証跡が残ります。
- **部署と社員ごとの権限**：機能ごとに「照会・登録/変更・取消」を、部署の標準と社員ごとの上書きで決めます。営業部は会社情報を、経理部は得意先を変更できません。
- **現場の入力に合わせた画面**：伝票を見ながら Enter だけで打てます。ケース売り・バラ売りの単位換算、分割出荷、直接売上、返品・値引きにも対応します。
- **テストと設計書**：業務ルールを単体テスト、画面から DB までを結合テスト、画面の操作をブラウザテストで固定しています。設計書は [docs/design/](docs/design/README.md) にあります。

## 操作の流れ（受注 → 出荷・売上 → 請求締め → 入金 → 売掛金残高）

![受注から売掛金残高までの操作](docs/images/flow.gif)

ブラウザテストと同じ仕組み（Playwright）で、実際の画面を操作して録画したものです（[tools/record-flow](tools/record-flow/record-flow.ps1) で作り直せます）。

## 画面

| ログイン（役割ごとのデモユーザー） | 受注（一部出荷の受注残） |
|---|---|
| ![ログイン](docs/images/login.png) | ![受注](docs/images/order.png) |

| 出荷・売上（仕訳の自動生成、赤伝・訂正） | 請求書（繰越・消費税・入金予定日） |
|---|---|
| ![出荷・売上](docs/images/slip.png) | ![請求書](docs/images/invoices.png) |

| 合計残高試算表（元帳へのリンク） | 部署の権限（機能 × 照会・登録・取消） |
|---|---|
| ![試算表](docs/images/trial-balance.png) | ![権限](docs/images/permissions.png) |

> 登場する会社名・取引はすべて架空のデモデータです。

## 業務の範囲

```mermaid
flowchart LR
    subgraph 販売["販売（Phase 1〜2）"]
        受注 --> 出荷["出荷・売上計上"] --> 請求["請求締め"] --> 入金["入金登録"]
        出荷 -.-> 納品書
        請求 -.-> 適格請求書
    end
    subgraph 購買["購買・在庫（Phase 3）"]
        発注 --> 入荷["入荷・検品"] --> 仕入["仕入（請求書と突合）"] --> 支払
        入荷 --> 在庫["在庫（受払・評価）"]
    end
    subgraph 製造["製造・原価（Phase 4）"]
        製造指図 --> 原価計算
    end
    在庫 --> 出荷
    出荷 & 入金 & 入荷 & 支払 & 原価計算 --> 仕訳["仕訳の自動生成"] --> 帳簿["仕訳帳・総勘定元帳・試算表"]
```

| フェーズ | 内容 | 状態 |
|---|---|---|
| Phase 0 | 認証、権限（部署・社員）、マスタ（得意先・請求先・納入先・商品・単位・部署・社員・休日・会社・勘定科目）、電子印、CI | ✅ 実装済み |
| Phase 1 | 受注 → 出荷・売上（仕訳の自動生成）→ 納品書 PDF → 請求締め → 適格請求書 PDF | ✅ 実装済み |
| Phase 2 | 入金登録、入金の帳票（入金残一覧・入金明細一覧・入金集計）、売掛金の年齢表、貸倒引当金、月次残高と残高再計算 | ✅ 実装済み（請求は繰越方式。銀行の入金明細から請求先を特定して入金を登録する「消込」は、Go のバッチ `tools/bank-matcher` と、本体の API・未消込の入金の画面で実装済み） |
| Phase 3 | 発注 → 仕入 → 在庫（移動平均法・先入先出法）、売上原価対立法、棚卸減耗 | 🚧 設計中（[設計書](docs/design/08-purchasing-inventory.md)） |
| Phase 4 | 個別原価計算、総合原価計算、標準原価計算と差異分析 | 予定 |

## 簿記の論点と実装の対応

<details>
<summary>論点ごとの実装とテストの一覧を開く</summary>

| 論点 | 実装 | テスト |
|---|---|---|
| 適格請求書の端数処理（1請求書・税率ごとに1回） | [TaxCalculator.cs](src/BusinessCore.Domain/Tax/TaxCalculator.cs) | [TaxCalculatorTests.cs](tests/BusinessCore.Domain.Tests/Tax/TaxCalculatorTests.cs) |
| 標準税率・軽減税率と税率の改定履歴 | [TaxRate.cs](src/BusinessCore.Domain/Tax/TaxRate.cs) | [TaxRateTableTests.cs](tests/BusinessCore.Domain.Tests/Tax/TaxRateTableTests.cs) |
| 適格請求書発行事業者の登録番号（形式とチェックディジット） | [InvoiceRegistrationNumber.cs](src/BusinessCore.Domain/Tax/InvoiceRegistrationNumber.cs) | [InvoiceRegistrationNumberTests.cs](tests/BusinessCore.Domain.Tests/Tax/InvoiceRegistrationNumberTests.cs) |
| 締日と締め期間（20日締め・末日締め・うるう年） | [ClosingDay.cs](src/BusinessCore.Domain/Masters/ClosingDay.cs) | [ClosingDayTests.cs](tests/BusinessCore.Domain.Tests/Masters/ClosingDayTests.cs) |
| 複数回の締日（最大6回）と都度締め | [ClosingSchedule.cs](src/BusinessCore.Domain/Masters/ClosingSchedule.cs) | [ClosingScheduleTests.cs](tests/BusinessCore.Domain.Tests/Masters/ClosingScheduleTests.cs) |
| 入金予定日の休日調整（前営業日・翌営業日） | [WorkingDayCalendar.cs](src/BusinessCore.Domain/Masters/WorkingDayCalendar.cs) | [WorkingDayCalendarTests.cs](tests/BusinessCore.Domain.Tests/Masters/WorkingDayCalendarTests.cs) |
| 支払条件（末日締め翌月末払い など） | [Customer.cs](src/BusinessCore.Domain/Masters/Customer.cs) | [CustomerTests.cs](tests/BusinessCore.Domain.Tests/Masters/CustomerTests.cs) |
| 消費税の計算単位（請求・伝票・明細）と丸め、得意先の指定なし | [TradeSettings.cs](src/BusinessCore.Domain/Masters/TradeSettings.cs) | [TaxCalculationUnitTests.cs](tests/BusinessCore.Domain.Tests/Tax/TaxCalculationUnitTests.cs) |
| 伝票単位の消費税の手入力（相手との端数差の調整） | [SalesTax.cs](src/BusinessCore.Domain/Sales/SalesTax.cs) | [SalesTaxAdjustmentTests.cs](tests/BusinessCore.Domain.Tests/Sales/SalesTaxAdjustmentTests.cs) |
| 受注残と出荷状態（受注は簿記上の取引ではないので仕訳なし） | [SalesOrder.cs](src/BusinessCore.Domain/Sales/SalesOrder.cs) | [SalesOrderTests.cs](tests/BusinessCore.Domain.Tests/Sales/SalesOrderTests.cs) |
| 決算月と会計年度 | [FiscalYear.cs](src/BusinessCore.Domain/Accounting/FiscalYear.cs) | [FiscalYearTests.cs](tests/BusinessCore.Domain.Tests/Accounting/FiscalYearTests.cs) |
| 勘定科目の5要素と通常残高（評価勘定を含む） | [Account.cs](src/BusinessCore.Domain/Accounting/Account.cs) | [AccountTests.cs](tests/BusinessCore.Domain.Tests/Accounting/AccountTests.cs) |
| 請求前の訂正（赤伝＋訂正後の伝票）と、請求後の金額調整・消費税調整 | [SalesSlip.cs](src/BusinessCore.Domain/Sales/SalesSlip.cs) | [SlipCorrectionTests.cs](tests/BusinessCore.Domain.Tests/Sales/SlipCorrectionTests.cs) |
| 総勘定元帳・得意先元帳・合計残高試算表（繰越と損益の扱い） | [TrialBalance.cs](src/BusinessCore.Domain/Accounting/TrialBalance.cs) | [TrialBalanceTests.cs](tests/BusinessCore.Domain.Tests/Accounting/TrialBalanceTests.cs) |
| 商品の販売単位と換算数量（ケース売り・バラ売り） | [ProductUnit.cs](src/BusinessCore.Domain/Masters/ProductUnit.cs) | [ProductUnitTests.cs](tests/BusinessCore.Domain.Tests/Masters/ProductUnitTests.cs) |
| 繰越方式の請求締め、請求単位の消費税の確定と差額の調整仕訳 | [Invoice.cs](src/BusinessCore.Domain/Billing/Invoice.cs) | [InvoiceTests.cs](tests/BusinessCore.Domain.Tests/Billing/InvoiceTests.cs) |
| 入金の回収方法（振込・現金・手形・電子記録債権）と支払手数料の仕訳 | [Receipt.cs](src/BusinessCore.Domain/Billing/Receipt.cs) | [BillingTests.cs](tests/BusinessCore.IntegrationTests/BillingTests.cs) |
| 納品書（伝票単位は適格請求書：登録番号と税率ごとの消費税） | [DeliveryNoteService.cs](src/BusinessCore.Application/Reports/DeliveryNoteService.cs) | [DeliveryNoteTests.cs](tests/BusinessCore.IntegrationTests/DeliveryNoteTests.cs) |
| 入金の複数明細（相殺・売上割引・値引き・入金差額）と消費税の戻し | [Receipt.cs](src/BusinessCore.Domain/Billing/Receipt.cs) | [InvoiceTests.cs](tests/BusinessCore.Domain.Tests/Billing/InvoiceTests.cs) |
| 明細の区分（返品・値引き・割戻し・サンプル）、受注残と失注、直接売上 | [LineCategory.cs](src/BusinessCore.Domain/Masters/LineCategory.cs) | [LineCategoryTests.cs](tests/BusinessCore.Domain.Tests/Sales/LineCategoryTests.cs) |
| 売上計上基準（出荷日・売上日・納品日・検収）と請求日、分割出荷 | [SalesSlip.cs](src/BusinessCore.Domain/Sales/SalesSlip.cs) | [SalesSlipTests.cs](tests/BusinessCore.Domain.Tests/Sales/SalesSlipTests.cs) |
| 仕訳の自動生成（貸借の一致）、赤伝と赤仕訳 | [JournalEntry.cs](src/BusinessCore.Domain/Accounting/JournalEntry.cs) | [SalesSlipTests.cs](tests/BusinessCore.Domain.Tests/Sales/SalesSlipTests.cs) |

</details>

例：105円（10%）の明細が3行ある請求書では、明細ごとに切り捨てると消費税は 10円×3 = **30円** ですが、
インボイス制度のルールどおり税率ごとに合計してから1回だけ端数処理すると 315円×10% = 31.5 → **31円** になります。

## 設計

```
src/
  BusinessCore.Domain/          業務ルール（税計算・締日・勘定科目など）。他の層に依存しない
  BusinessCore.Application/     ユースケース（マスタ管理、受注・出荷・売上、請求締め、入金、元帳・試算表）
  BusinessCore.Infrastructure/  EF Core（SQL Server）、Identity、監査項目、初期データ
  BusinessCore.Web/             ASP.NET Core MVC（画面・認可）
tests/
  BusinessCore.Domain.Tests/        単体テスト
  BusinessCore.IntegrationTests/    本物の SQL Server でアプリ全体を動かす結合テスト
  BusinessCore.BrowserTests/        ブラウザから画面を操作するテスト（Playwright）
tools/
  sales-sender/                     売上明細 CSV を WebAPI へ送る連携ツール（Python）
  sales-analysis/                   売上明細 CSV から月別推移・前年比・ABC 分析のレポートを作る分析ツール（Python、pandas）
  web-scripts/                      画面の JavaScript（TypeScript、jQuery のまま型を付ける）。`tsc` で wwwroot/js に出力する
  sales-dashboard/                  売上ダッシュボード（TypeScript、React）。基幹の JSON API を呼んで、グラフと表を描く
  bank-matcher/                     銀行の入金明細（全銀形式）を読んで請求先を特定する照合ツール（Go、標準ライブラリのみ。`--commit` で本体の API に登録・預けをする）
```

### 設計で決めたこと

- **確定した伝票は削除しない**：訂正は赤黒処理（マイナス伝票で取り消して作り直す）にして、監査証跡を残す。マスタも物理削除せず「無効」にする。
- **伝票は当時の内容を保つ**：商品名・単位、担当者の部署、納入先の名称と住所は、受注した時点の値を保存する。後でマスタを変えても過去の伝票は変わらない。納品書は出荷した時点、請求書は締めた時点の会社・得意先の内容と印影を保存し、再発行しても同じ内容で印字する。
- **取引をやめた相手や商品も後処理はできる**：無効にした得意先は新しい受注と売上を止めるが、出荷済みの分の請求と入金、返品と値引きはできる。無効にした商品も返品には選べる。
- **楽観ロックと二重送信の防止**：全テーブルに `rowversion` を持たせ、他の人が先に更新していたら上書きしない。登録画面には一度だけ使える送信番号を持たせ、連打やブラウザーの再送で伝票が二重にならないよう、サーバーと DB の一意制約で守る。
- **監査項目**：作成者・更新者・日時を、保存時に EF Core のインターセプターで自動で記録する。
- **業務日付は日本時間**：クラウドのサーバーは UTC で動くことが多いため、日付は `Asia/Tokyo` に変換して求める（UTC のままだと 0〜9時の取引が前日になる）。
- **税率はマスタではなくコード**：税率は法令で決まる値なので、改定履歴つきでドメイン層に持ち、テストで固定する。
- **職務分掌と権限**：機能ごとに「照会・登録/変更・取消」を、部署の標準の権限と社員ごとの上書きで決める。営業部は会社情報を、経理部は得意先を変更できない。管理者は設定ミスで締め出されない。
- **伝票を見ながら打てる入力**：Enter で項目移動と行追加、コードの直接入力と虫眼鏡検索（F2）。画面は Bootstrap と jQuery。
- **税計算はサーバーだけ**：画面のプレビューも保存も同じドメインのコードで計算し、JavaScript に計算式を持たない。
- **印影の登録はデモモードでは無効**：誰でもログインできる環境に画像を置けないようにする。
- **マイグレーションは起動時に適用**：手元で起動するだけで、データベースの作成と更新が済むようにしている。

## 技術選定の理由

| 部分 | 言語・技術 | 選んだ理由 |
|---|---|---|
| 本体（業務画面・API・帳票） | C# / ASP.NET Core | 業務システムで需要が高い。型が強く、トランザクションと帳票まわりを堅く書ける |
| 画面のスクリプト | TypeScript | 入力項目と区分値が多い画面で、型によって画面側のバグを減らすため |
| 売上ダッシュボード（tools/sales-dashboard） | TypeScript / React | 期間やグラフの切り替えで画面の状態が増えるため、部品に分けて書く。API の形の食い違いは、型と JSON の見本で検出する |
| 入金照合バッチ（tools/bank-matcher） | Go | 1つの実行ファイルで配布でき、起動が速い。本体から切り離し、API とトークン認証で連携する構成にした |
| 売上 CSV の連携・分析（tools/sales-sender、tools/sales-analysis） | Python | CSV の検証と、pandas での集計・分析が短く書ける |
| 勤怠管理（attendance） | Java / Spring Boot | 別のアプリ・別のデータベースのサブシステムとして作り、基幹と API でつなぐ構成にした |

需要のある言語を経験することを前提に、それぞれ向いている役割に割り当てています。本体と別の言語で書いた部分は、本体の内部には入らず、API（トークン認証）か、CSV などのファイルを通してだけつなぎます。方式の詳細は [方式設計](docs/design/06-architecture.md#言語技術の選択) にあります。

## 設計書

業務フロー、画面、データベース（ER 図とテーブル定義）、業務ルール、方式の設計は [docs/design/](docs/design/README.md) にまとめています。

## Docker で動かす

Docker があれば、.NET も SQL Server も入れずに、アプリとデータベースをまとめて起動できます。

```bash
docker compose up -d --build
```

起動したら <http://localhost:8080> を開き、ログイン画面の「デモユーザーでログイン」から入ります。初回の起動は、データベースの作成とデモデータの登録のため、1〜2分かかります。

- 起動時にマイグレーションを適用し、サンプルのマスタと、受注から請求までのデモ用の取引（その前の2年分の履歴を含む）を入れます。履歴の作成には、初回だけ30秒以上かかります。
- 止めるときは `docker compose down`（データは残ります）、データも消すときは `docker compose down -v` です。
- パスワードと「デモユーザーでログイン」は、手元で試す専用の設定です。誰でもアクセスできる環境では使わないでください。

## ローカルで動かす

Docker を使わずに動かす場合。必要なもの：.NET 10 SDK と、SQL Server（Windows なら LocalDB、Mac/Linux なら Docker）。売上ダッシュボード（TypeScript）の画面を使うときは、Node.js 22.12 以上も必要です。

```bash
dotnet tool restore
dotnet run --project src/BusinessCore.Web
```

- ダッシュボードの画面（TypeScript）は、Debug のビルドのときに自動で作られます（`BusinessCore.Web.csproj` の `BuildDashboard`。初回は `npm ci` も走るので少し時間がかかります）。Node.js がないと作られず、メニューの「ダッシュボード」は「読み込んでいます」の案内のまま変わりません（ほかの画面には影響しません）。Release のビルド（CI・Docker）は、それぞれの手順で作ります。詳しくは [tools/sales-dashboard/README.md](tools/sales-dashboard/README.md) を見てください。
- 画面の JavaScript（TypeScript、`tools/web-scripts`）も、Debug のビルドのときに自動で作られます（`BuildWebScripts`）。**Node.js がないと作られず、画面の動き（金額のカンマ区切り、確認ダイアログ、虫眼鏡など）が効きません**。詳しくは [tools/web-scripts/README.md](tools/web-scripts/README.md) を見てください。
- 開発環境では、起動時に LocalDB（`(localdb)\MSSQLLocalDB`）へデータベースを作り、サンプルデータを入れます。ログイン画面の「デモユーザーでログイン」は、開発環境の設定（`Demo:Enabled=true`）で使えます（既定は無効）。
- 受注が1件もないときは、前々月から当日までのデモ用の取引（受注・出荷・売上・入金・請求）も作ります（`Database:SeedDemoData`）。開発環境と Docker では、その前の2年分の履歴（月ごとの売上・入金・請求締め）も作るので、売上集計の「前年同期と比べる」を確かめられます（`Database:SeedDemoHistory`。起動が少し長くなります。月ごとの比べ方は、売上日の範囲を年初から今日までにして、1段目の軸を「売上月」にすると見やすいです）。**履歴は、取引がまだない DB にだけ作ります。** すでに起動したことのある DB には入らないので、履歴が欲しいときは DB を作り直してください（LocalDB なら `dotnet ef database drop --force --project src/BusinessCore.Infrastructure --startup-project src/BusinessCore.Web`、Docker なら `docker compose down -v`）。作成中（初回の起動で30秒ほど）にアプリを止めると、履歴が途中までしか入らないので、そのときも DB を作り直してください。
- LocalDB がない場合は `docker compose up -d sqlserver` で SQL Server だけを起動し、[docker-compose.yml](docker-compose.yml) のコメントにある接続文字列を指定してください。

## テスト

```bash
# 全テスト（結合テストとブラウザテストは Testcontainers で SQL Server のコンテナを起動。Docker が必要）
# ブラウザテストの初回は、ビルドしてから Playwright のブラウザを入れます
dotnet build
pwsh tests/BusinessCore.BrowserTests/bin/Debug/net10.0/playwright.ps1 install chromium
dotnet test
```

Docker がない Windows では、LocalDB と、インストール済みの Edge で動かせます（PowerShell）。

```powershell
$env:BUSINESSCORE_TEST_CONNECTION = "Server=(localdb)\MSSQLLocalDB;Trusted_Connection=True;TrustServerCertificate=True"
$env:BROWSER_CHANNEL = "msedge"
dotnet test
```

## コードの静的解析

- **C#**：.NET の標準の分析と StyleCop（XML コメントの抜け）を `dotnet build` で検査し、警告はエラーにします。ただし XML コメントの指摘は、手元では警告、CI ではエラーです。
- **画面の JavaScript（TypeScript）**：`tsc` の型検査（`strict` など）と ESLint（typescript-eslint）を、CI で行い、失敗にします。Node.js は、これらと、画面のスクリプトを作るときに使います。

```bash
cd tools/web-scripts
npm ci
npm run typecheck
npm run lint
```

## 帳票とライセンス

郵便番号からの住所検索は、日本郵便の[郵便番号データ](https://www.post.japanpost.jp/service/search/zipcode/download/utf-zip.html)（日本郵便は著作権を主張せず、自由に配布できる）を同梱しています。更新は `tools/build-postal-data.js` で作り直します。

帳票の PDF は [QuestPDF](https://www.questpdf.com/)（Community ライセンス：個人や年間売上100万米ドル未満の組織は無料）で作成しています。日本語フォントは Noto Sans JP（[SIL Open Font License](src/BusinessCore.Infrastructure/Reports/Fonts/LICENSE.txt)）を同梱しています。

## CI

プルリクエストと `main` への push で、GitHub Actions がビルドとテストを行います。
