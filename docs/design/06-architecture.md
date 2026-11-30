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
| Application | 画面の入力の受け取り、ユースケース、検索。DB は `IAppDbContext` を通して使う | Domain、EF Core の抽象 |
| Infrastructure | DbContext とマイグレーション、Identity、監査、採番、初期データ | Application |
| Web | コントローラー、Razor、静的ファイル、認可 | Application、Infrastructure（組み立て） |

## 認証と認可

- ASP.NET Core Identity の Cookie 認証。有効期限は8時間（操作で延長）。ログインに5回続けて失敗するとロックする。
- すべての画面をログイン必須にし、ログイン画面などだけを匿名で開ける。
- 登録・変更はロールで制限する（画面のボタンを隠すだけでなく、サーバーで確認する）。
- すべての POST で偽造防止トークン（CSRF 対策）を確認する。
- デモユーザーのログインボタンは `Demo:Enabled`、印影画像の登録は `Demo:AllowImageUpload` で切り替える。デモユーザーのパスワードは推測できない乱数にする。
- 印影の画像は、ログインした利用者なら表示できる。応答には `nosniff` を付ける。

## データの整合性

| 項目 | 方式 |
|---|---|
| 排他制御 | 楽観ロック。`rowversion` を画面に持たせ、他の人が先に更新していたら上書きせずに知らせる |
| 監査 | 保存時にインターセプターが作成者・更新者・日時を記録する |
| 採番 | SQL Server の SEQUENCE（受注 `SO`、出荷・売上 `SL`、仕訳 `JE`） |
| 出荷と計上 | 受注残、伝票、仕訳を1回の保存でまとめて反映する。受注の行バージョンで同時出荷を防ぐ |
| 接続の再試行 | Azure SQL の一時停止からの復帰に備えて `EnableRetryOnFailure` を使う。そのため1つの業務操作は、原則1回の保存で完結させる |
| 日付 | 業務日付は日本時間（`BusinessCalendar`）。日時は UTC で保存し、表示で日本時間にする |

例外：印影の差し替えは、画像の保存と参照の更新を2回に分けて行う（画像の ID が必要なため）。

## 入力チェックとエラー

| 段階 | 内容 |
|---|---|
| 画面（jQuery Validation） | 必須、桁数、形式 |
| 入力クラスの属性 | 同じ内容をサーバーで確認 |
| ドメイン・ユースケース | 業務ルール（`DomainException`）。画面の上部に表示 |
| データベース | 一意制約、外部キー、CHECK 制約 |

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
| `customer-form.js` | 締め方などに応じた欄の表示切り替え |
| `site.js` | 確認ダイアログ、二重送信の防止などの共通処理 |

## テスト

| 種類 | 対象 | 方法 |
|---|---|---|
| 単体テスト（127件） | ドメインの業務ルール | xUnit |
| 結合テスト（56件） | 画面の送信から DB まで、権限、排他制御 | WebApplicationFactory と本物の SQL Server（CI はコンテナ、開発機は LocalDB も可） |

画面の JavaScript の動き（虫眼鏡、Enter 移動）は自動テストに含まれておらず、ブラウザで確認している。

## CI/CD と運用

- `main` 向けの Pull Request と `main` への push で、ビルド（警告はエラー扱い）とテストを実行する（GitHub Actions）。
- Azure へのデプロイは、リポジトリ変数 `AZURE_WEBAPP_NAME` を設定するまで実行しない。
- マイグレーションは `Database:MigrateOnStartup` が有効ならアプリの起動時に適用する。開発環境の既定は有効。公開環境の設定は [Azure への公開手順](../azure-setup.md) を参照。
- 列の置き換えを含むマイグレーションは、登録済みのデータを移し替えてから古い列を削除する。

## 既知の制限

- 受注の得意先名・担当者名は、現在のマスタの名称を表示する（金額と、商品名・部署・納入先は受注した時点の値）。
- 土曜・日曜が営業日の会社には対応していない。
- 祝日は初期データの 2027年末まで。以降は手で登録する。
- 帳票（納品書・請求書）は未実装。
- 会計期間の締め（締めた期間への登録を禁止する仕組み）は未対応。
- 受注残の打ち切り（出荷しない残りを完了にする操作）は未対応。
- 公開環境は無料枠のため、しばらく使わないと最初の表示に時間がかかる想定。
