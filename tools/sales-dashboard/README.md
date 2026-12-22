# sales-dashboard（売上ダッシュボード）

基幹システムの**売上ダッシュボード**です。React + TypeScript（Vite）で作り、基幹の**読み取り専用 JSON API**（`GET /api/sales-dashboard`）を呼んで、売上の推移と得意先別・商品別の上位をグラフと表で見せます。
基幹の画面（メニューの「ダッシュボード」→ `/Dashboard`）の中に描かれるので、ログインと権限（売上の照会）は、基幹の Cookie 認証をそのまま使います。

```mermaid
flowchart LR
    browser["ブラウザ<br/>React + TypeScript<br/>(wwwroot/dashboard)"] -->|"GET /api/sales-dashboard?from&to<br/>（ログインの Cookie）"| api["基幹 Web アプリ<br/>SalesDashboardApiController"]
    api --> service["SalesDashboardService"] --> summary["SalesSummaryService<br/>（売上集計と同じ集計）"]
```

## 見られるもの

- **合計**：売上（税抜）、前年同期、前年比、伝票数（赤伝は引く）。
- **月別の売上**：棒グラフ（売上）と折れ線（前年同月）。同じ数字の表は「数字で見る」で開く。期間の終わりが月の途中なら、最後の月が途中までだという注意書きが出る。
- **得意先別・商品別の上位 10**：売上と構成比（棒の長さ）。
- 期間は画面で変えられる（既定は、11 か月前の月初から今日まで）。

数字は基幹の「売上集計」と同じ集計（`SalesSummaryService`）から作っているので、同じ期間なら一致します（月別の売上と伝票数が、開発環境の履歴データ 25 か月で一致することを確認済み）。

## 準備（初回だけ）

Node.js 22.12 以上が必要です（PowerShell）。PowerShell の実行ポリシーで `npm` が止められるときは、`npm.cmd` と呼びます。

```powershell
cd "このフォルダのパス\tools\sales-dashboard"
npm.cmd install
```

## 使い方

### 基幹の画面の中で見る（本番と同じ形）

```powershell
npm.cmd run build        # ../../src/BusinessCore.Web/wwwroot/dashboard に dashboard.js と dashboard.css を作る
```

そのあと、基幹をいつもどおり起動して（F5 など）、ログイン後にメニューの「ダッシュボード」を開きます。

**Debug のビルド（F5 や `dotnet build`）では、この `npm run build` が自動で走ります**（`BusinessCore.Web.csproj` の `BuildDashboard`。初回は `npm ci` も。ソースが変わっていなければ作り直しません）。止めたいときは `-p:SkipDashboardBuild=true` を付けます。Node.js がないときは、案内を出して続けます。
Release（CI・Docker）は自動では作らず、それぞれの手順で、`dotnet publish` より前に作ります（静的ファイルの一覧はビルドのときに決まるため）。成果物はコミットしません（`.gitignore` 済み）。

### 手早く試す（開発サーバー）

```powershell
npm.cmd run dev          # http://localhost:5173/dashboard/
```

基幹を `https://localhost:7022`（`dotnet run --launch-profile https`）で起動し、同じブラウザで一度ログインしておきます（Cookie は、ポートが違っても同じホストなら共有されます）。`/api` と `/Account` は、基幹に中継されます。基幹の URL が違うときは、環境変数 `BACKEND_URL` で指定します。

### 検査とテスト

```powershell
npm.cmd run lint         # ESLint（typescript-eslint の型情報つき規則、React Hooks の規則）
npm.cmd run typecheck    # tsc（strict）
npm.cmd test             # Vitest（API の検証、通信、部品、画面全体）
```

TypeScript は 6.0 系に固定しています（ESLint 用の typescript-eslint が、7.x にまだ対応していないため）。

## 構成

```text
src/
  api/types.ts          API の型（基幹の SalesDashboardModel と同じ形）と、失敗の種類（ApiError）
  api/parse.ts          受け取った JSON を型に変える検証（型ガード）
  api/client.ts         fetchDashboard（401・403・400・通信エラー・形の違いを ApiError にする）
  hooks/useDashboard.ts 読み込み中・成功・失敗の状態（期間が変わったら前の通信を取り消す）
  components/           PeriodForm / KpiCards / MonthlyChart（recharts）/ RankingTable
  format.ts             円・割合・月・日付の表示
  App.tsx, main.tsx     画面全体と入口
tests/                  Vitest + Testing Library（jsdom）。fetch は差し替える
```

## このツールで使っている TypeScript の慣習

| 慣習 | 使っている場所 |
|---|---|
| `strict`、`noUncheckedIndexedAccess`、`exactOptionalPropertyTypes` | `tsconfig.json`（配列の `[0]` は `undefined` かもしれない、など、抜けを型で防ぐ） |
| `interface` と `readonly`（変えられない値） | `api/types.ts` |
| 判別可能なユニオン型（`status` で持つ情報が決まる） | `LoadState`、`switch` で分けると、枝の中で安全に使える（`App.tsx`） |
| リテラル型のユニオン | `ApiErrorKind` |
| `unknown` と型ガード（`as` で言い張らない） | `api/parse.ts`（`response.json()` の結果を 1 項目ずつ確かめる） |
| ジェネリクス | `readArray<T>`（`parse.ts`） |
| 専用のエラークラス | `ApiError`（種類を持つ。画面は種類で文言を決める） |
| `AbortController` で通信を取り消す | `useDashboard.ts`、`client.ts` |
| 依存の差し替え（テストしやすい形） | `fetchDashboard(range, { fetchImpl })` |
| カスタムフック | `useDashboard` |
| 型を使った ESLint（`recommendedTypeChecked`） | `eslint.config.mjs` |
| TSDoc（日本語） | すべての公開する関数・型 |

## 基幹側との約束

API の形は、基幹の `SalesDashboardModel`（C#、`src/BusinessCore.Application/Sales/SalesDashboardModel.cs`）と、このツールの `src/api/types.ts`、`src/api/parse.ts` の **3 か所**で同じにします。変えるときは 3 か所とも直します（形が違えば、`parse.ts` が「応答の○○が数値ではありません」と知らせます）。
JSON の項目名は小文字始まり（`topCustomers` など）、日付は `yyyy-MM-dd`、金額は税抜の円（数値）です。前年比は `percent`（%、基幹が小数第 1 位に丸めた値。画面は丸め直さず、桁を揃えて表示するだけ）で、合計と月ごとに入っています。
形の食い違いは、見本の JSON（`tests/contract/sales-dashboard.json`）で見つけます。この見本を、このツールのテスト（`parseDashboard` で読める）と基幹の結合テスト（本物の応答と項目名が同じ）の両方が使います。
期間は、開始の月と終了の月を含めて 60 か月まで、年は 1900〜2999 年です。商品別の上位に出る「商品なし」は、品名を直接入力した行のまとまりで、売上集計と同じ扱いです。

| 状態 | 意味 |
|---|---|
| 200 | ダッシュボード |
| 400 | 期間の誤り（開始が終了より後、60 か月を超える、年が範囲外）。理由は ProblemDetails の `detail`。日付の形の誤り（`from=abc`）は、ASP.NET Core が自動で 400 にするので `detail` はなく、項目ごとの `errors` が付く（画面は日付入力欄から選ぶので、通常は起きない） |
| 401 | ログインしていない（ログイン画面へはリダイレクトしない） |
| 403 | 売上の照会権限がない |
