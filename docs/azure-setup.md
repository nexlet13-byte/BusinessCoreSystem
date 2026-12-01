# Azure 無料構成のセットアップ

デモ環境を **0円** で公開するための手順です。

| リソース | プラン | 料金 |
|---|---|---|
| Azure App Service（Linux） | F1（Free） | 無料。CPU は 1日60分まで、Always On なし（初回アクセスが遅い） |
| Azure SQL Database | 無料オファー（サーバーレス） | 無料。毎月 10万 vCore 秒・32GB まで。上限に達したら **自動一時停止**（課金されない設定にする） |

- DB への接続は **マネージド ID**（Microsoft Entra 認証）です。接続文字列にパスワードを書きません。
- GitHub Actions からのデプロイは **OIDC**（フェデレーション資格情報）です。GitHub にパスワードやシークレットキーを保存しません。

> 前提：Azure アカウント、GitHub にリポジトリを push 済み。
> コマンドは Azure Portal の **Cloud Shell**（Bash）で実行すれば、PC に Azure CLI を入れなくて済みます（ログインも不要）。

## 1. 変数

```bash
RG=rg-businesscore-portfolio
LOCATION=japaneast
SQL_SERVER=sql-businesscore-<一意な名前>
SQL_DB=businesscore
PLAN=asp-businesscore
APP=app-businesscore-<一意な名前>          # https://<APP>.azurewebsites.net になる
GITHUB_REPO=<GitHubユーザー名>/<リポジトリ名>
ME=$(az ad signed-in-user show --query id -o tsv)
ME_UPN=$(az ad signed-in-user show --query userPrincipalName -o tsv)
```

## 2. Azure SQL Database（無料オファー）

```bash
az group create -n $RG -l $LOCATION

# Entra 認証のみのサーバー（SQL 認証のパスワードを作らない）。管理者は自分。
az sql server create -g $RG -n $SQL_SERVER -l $LOCATION \
  --enable-ad-only-auth --external-admin-principal-type User \
  --external-admin-name "$ME_UPN" --external-admin-sid $ME

# 無料オファーのデータベース。上限に達したら課金せずに自動一時停止する。
az sql db create -g $RG -s $SQL_SERVER -n $SQL_DB \
  --edition GeneralPurpose --compute-model Serverless --family Gen5 --capacity 2 \
  --use-free-limit --free-limit-exhaustion-behavior AutoPause

# Azure 内のサービス（App Service）からの接続を許可
az sql server firewall-rule create -g $RG -s $SQL_SERVER -n AllowAzureServices \
  --start-ip-address 0.0.0.0 --end-ip-address 0.0.0.0
```

## 3. App Service（F1・Linux）

```bash
az appservice plan create -g $RG -n $PLAN --is-linux --sku F1
az webapp create -g $RG -p $PLAN -n $APP --runtime "DOTNETCORE:10.0"

# システム割り当てマネージド ID を有効にする
az webapp identity assign -g $RG -n $APP

# 接続文字列（パスワードなし。マネージド ID で接続）
az webapp config connection-string set -g $RG -n $APP --connection-string-type SQLAzure \
  --settings BusinessCore="Server=tcp:$SQL_SERVER.database.windows.net,1433;Database=$SQL_DB;Authentication=Active Directory Managed Identity;Encrypt=True;"

# アプリ設定：起動時にマイグレーションを適用し、デモ用のマスタと取引データを入れる
az webapp config appsettings set -g $RG -n $APP --settings \
  Database__MigrateOnStartup=true Database__SeedSampleData=true Database__SeedDemoData=true Demo__Enabled=true

az webapp update -g $RG -n $APP --https-only true
```

## 4. App Service のマネージド ID に DB の権限を付ける

Azure Portal の「クエリ エディター」か、`sqlcmd`（Entra 認証）で **データベース `businesscore`** に対して実行します。
`<APP>` は App Service の名前です。

```sql
CREATE USER [<APP>] FROM EXTERNAL PROVIDER;
ALTER ROLE db_datareader ADD MEMBER [<APP>];
ALTER ROLE db_datawriter ADD MEMBER [<APP>];
ALTER ROLE db_ddladmin  ADD MEMBER [<APP>];   -- 起動時のマイグレーション用
```

## 5. GitHub Actions からのデプロイ（OIDC）

```bash
APP_ID=$(az ad app create --display-name "github-businesscore-deploy" --query appId -o tsv)
az ad sp create --id $APP_ID
az ad app federated-credential create --id $APP_ID --parameters "{
  \"name\": \"github-main\",
  \"issuer\": \"https://token.actions.githubusercontent.com\",
  \"subject\": \"repo:$GITHUB_REPO:environment:production\",
  \"audiences\": [\"api://AzureADTokenExchange\"]
}"

WEBAPP_ID=$(az webapp show -g $RG -n $APP --query id -o tsv)
az role assignment create --assignee $APP_ID --role "Website Contributor" --scope $WEBAPP_ID

echo "AZURE_CLIENT_ID=$APP_ID"
echo "AZURE_TENANT_ID=$(az account show --query tenantId -o tsv)"
echo "AZURE_SUBSCRIPTION_ID=$(az account show --query id -o tsv)"
```

GitHub リポジトリの **Settings → Secrets and variables → Actions** で設定します。

| 種類 | 名前 | 値 |
|---|---|---|
| Secrets | `AZURE_CLIENT_ID` | 上で表示された値 |
| Secrets | `AZURE_TENANT_ID` | 上で表示された値 |
| Secrets | `AZURE_SUBSCRIPTION_ID` | 上で表示された値 |
| Variables | `AZURE_WEBAPP_NAME` | `$APP` の値 |

**Settings → Environments** で `production` 環境を作っておきます。

設定後に `main` へ push すると、ビルド → テスト → デプロイが自動で動きます。
（`AZURE_WEBAPP_NAME` を設定するまでは、デプロイのジョブはスキップされます。）

## 注意

- F1 は一定時間アクセスがないと停止します。最初の表示に数十秒かかることがあります（SQL の自動一時停止からの復帰も含む）。
- 無料オファーの上限（毎月10万 vCore 秒）を超えると、翌月まで DB が一時停止します。デモ用途なら通常は超えません。
- 帳票（PDF）の日本語フォント（Noto Sans JP）はアプリに同梱しているので、追加の設定は要りません。
