# 基幹業務システム（ASP.NET Core）のコンテナイメージ。
# 使い方は docker-compose.yml を参照（docker compose up -d --build）。

# ---- 売上ダッシュボード（TypeScript）のビルド ----
# 成果物は、基幹の Web アプリが静的ファイルとして配る場所（src/BusinessCore.Web/wwwroot/dashboard）に出力される。
# dotnet publish より前に作る（静的ファイルの一覧は、ビルド時に決まるため）。
FROM node:24-slim AS frontend
WORKDIR /repo/tools/sales-dashboard
COPY tools/sales-dashboard/package.json tools/sales-dashboard/package-lock.json ./
RUN npm ci
COPY tools/sales-dashboard ./
RUN npm run build

# ---- 画面の JavaScript（TypeScript）のビルド ----
# 成果物は、wwwroot/js に出力される（tsconfig.json の outDir）。手書きのままの .js は、ビルドの段で COPY src で入る。
FROM node:24-slim AS web-scripts
WORKDIR /repo/tools/web-scripts
COPY tools/web-scripts/package.json tools/web-scripts/package-lock.json ./
RUN npm ci
COPY tools/web-scripts ./
RUN npm run build

# ---- ビルド ----
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

# 先にプロジェクトファイルだけを写して復元する。ソースを変えても、NuGet のダウンロードは使い回される。
COPY global.json Directory.Build.props Directory.Packages.props .editorconfig ./
COPY src/Directory.Build.props src/stylecop.json src/
COPY src/BusinessCore.Domain/BusinessCore.Domain.csproj src/BusinessCore.Domain/
COPY src/BusinessCore.Application/BusinessCore.Application.csproj src/BusinessCore.Application/
COPY src/BusinessCore.Infrastructure/BusinessCore.Infrastructure.csproj src/BusinessCore.Infrastructure/
COPY src/BusinessCore.Web/BusinessCore.Web.csproj src/BusinessCore.Web/
RUN dotnet restore src/BusinessCore.Web/BusinessCore.Web.csproj

# 月次残高と在庫の照合の SQL（アプリに埋め込む。docs/sql が正本）
COPY docs/sql/check-monthly-balances.sql docs/sql/check-inventory.sql docs/sql/
COPY src src
COPY --from=frontend /repo/src/BusinessCore.Web/wwwroot/dashboard src/BusinessCore.Web/wwwroot/dashboard
COPY --from=web-scripts /repo/src/BusinessCore.Web/wwwroot/js src/BusinessCore.Web/wwwroot/js
RUN dotnet publish src/BusinessCore.Web/BusinessCore.Web.csproj -c Release --no-restore -o /app

# ---- 実行 ----
FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app

# 日付は日本時間で扱うので、時刻帯も合わせておく（待ち受けは .NET のイメージの既定の 8080 番）。
ENV TZ=Asia/Tokyo

# ログインの Cookie などの暗号鍵の置き場。ボリュームにしても書き込めるよう、実行ユーザー（app）の持ち物にしておく。
RUN mkdir -p /home/app/.aspnet/DataProtection-Keys && chown -R app:app /home/app/.aspnet

COPY --from=build /app .
USER app
EXPOSE 8080
ENTRYPOINT ["dotnet", "BusinessCore.Web.dll"]
