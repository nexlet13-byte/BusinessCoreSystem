# web-scripts（画面の JavaScript）

基幹システムの画面（ASP.NET Core MVC）で使う **JavaScript を、TypeScript で書く**ためのフォルダーです。`src/*.ts` を `tsc` で `src/BusinessCore.Web/wwwroot/js/` に出力します。画面の HTML（Razor）は、従来どおり `<script src="~/js/xxx.js">` で読み込みます。

- jQuery・Bootstrap・jQuery Validation は、これまでどおり画面が読み込む（型だけ `@types/*` で付ける）。バンドラーは使わず、1ファイルが1つの classic script に出力される。
- 出力した `.js` は **commit しない**（`.gitignore` に入れてある）。Debug のビルド、CI、Docker のビルドで作る。
- TypeScript にした順に移している途中なので、まだ `src/` にないものは、`wwwroot/js/` に手書きの `.js` のまま残っている。移したら、同じ PR で `.js` を `git rm` し、`.gitignore` に足す。
- 型検査は厳しめ（`strict`・`noUncheckedIndexedAccess`・`noUnusedLocals` など）。`window.MoneyInput` などの共有は `src/globals.d.ts` に型を宣言する。

## 準備（初回だけ）

Node.js 22.12 以上が必要です（PowerShell）。PowerShell の実行ポリシーで `npm` が止められるときは、`npm.cmd` と呼びます。

```powershell
cd "このフォルダのパス\tools\web-scripts"
npm.cmd install
```

## 使い方

```powershell
npm.cmd run build        # wwwroot/js に .js を作る
npm.cmd run typecheck    # 型検査だけ（出力しない）
npm.cmd run lint         # ESLint
```

**Debug のビルド（F5 や `dotnet build`）では、`npm run build` が自動で走ります**（`BusinessCore.Web.csproj` の `BuildWebScripts`。初回は `npm ci` も。ソースが変わっていなければ作り直しません）。止めたいときは `-p:SkipScriptsBuild=true` を付けます。

**Node.js がないと、移したスクリプトの `.js` が作られず、その画面の入力補助などが動きません**（ビルドは続き、案内が出ます）。Release のビルドは自動では作らないので、CI（`ci-cd.yml` の `build-test`）と Docker（`Dockerfile` の `web-scripts` ステージ）が、それぞれ `npm ci && npm run build` で作ります。
