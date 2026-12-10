# システム概要

[設計書の目次](README.md)

## 目的

日商簿記の学習内容（消費税、締め処理、仕訳、原価計算）を、動く基幹業務システムとして実装して示すポートフォリオ。
会計として正しいことを、コードとテストで確かめられるようにする。

## 対象範囲と開発状況

| フェーズ | 内容 | 状態 |
|---|---|---|
| Phase 0 | 認証、権限（部署・社員）、各種マスタ（休日を含む）、電子印の登録、CI | 実装済み |
| Phase 1 | 受注 → 出荷・売上（仕訳の自動生成）→ 納品書 PDF → 請求締め → 適格請求書 PDF | 実装済み |
| Phase 2 | 入金と消込、売掛金の年齢表、貸倒引当金 | 入金登録まで実装済み |
| Phase 3 | 発注 → 仕入 → 在庫（移動平均法・先入先出法）、売上原価対立法、棚卸減耗 | 予定 |
| Phase 4 | 個別原価計算、総合原価計算、標準原価計算と差異分析 | 予定 |

公開サイトは運用しない（Azure 向けの手順は参考として [azure-setup.md](../azure-setup.md) に残す）。

## システム構成

```mermaid
flowchart LR
    browser["ブラウザ<br/>Bootstrap / jQuery"] -->|HTTPS| web["ASP.NET Core MVC<br/>(.NET 10)"]
    web -->|EF Core| db[("SQL Server")]
```

| 環境 | アプリケーション | データベース |
|---|---|---|
| 開発 | 手元の PC | SQL Server LocalDB（または Docker の SQL Server） |
| テスト（CI） | GitHub Actions | Testcontainers の SQL Server |
| 公開（未実施・参考） | Azure App Service F1 | Azure SQL Database（無料オファー） |

| 区分 | 採用しているもの |
|---|---|
| 言語・フレームワーク | C#、ASP.NET Core MVC (.NET 10 LTS) |
| データアクセス | EF Core 10（コードファースト、マイグレーション） |
| データベース | SQL Server（開発は LocalDB、Azure SQL Database にも対応する想定） |
| 画面 | Razor、Bootstrap 5、jQuery 3（ライブラリは配布物に同梱し、CDN は使わない） |
| 認証 | ASP.NET Core Identity（Cookie 認証） |
| 帳票 | QuestPDF（Community ライセンス）、Noto Sans JP を同梱 |
| テスト | xUnit、WebApplicationFactory、Testcontainers |

## 利用者と権限

使える機能は、**部署の標準の権限**と、**社員ごとの上書き**で決める。社員とログインユーザーは1対1で、社員は1つの部署に所属する。

- 権限は、機能ごとに「照会」「登録・変更」「取消」の3つ。登録・変更か取消を許可すると、照会もできる。
- 「取消」は、マスタでは無効にする（論理削除）操作、伝票では取消・赤伝・失注にあたる。
- 社員の上書きは、「部署に従う」「許可」「禁止」から選ぶ。上書きがあればそちらが優先される。
- 管理者（`Admin` ロール）は、設定に関係なくすべての機能を使える（権限設定で締め出されない）。
- 社員に紐づかないユーザー（管理者を除く）は、何も使えない。

デモ環境では、ログイン画面のボタンから、管理者・営業部・経理部のデモユーザーにパスワードなしでログインできる。
