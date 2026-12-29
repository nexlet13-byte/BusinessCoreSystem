# 勤怠管理システム（Java）

基幹業務システムの**サブシステム**です。基幹（.NET）とは別のアプリ・別の DB で、最終的に API で給与・預り金の仕訳を基幹へ送ります。設計は [docs/design/11-attendance.md](../docs/design/11-attendance.md)。

**現在の段階：J5b（給与明細）**。ログイン、マスタ（社員・勤務区分・会社の休日・部署。管理者だけ）、パスワード変更、打刻（出勤・退勤。1日に複数組）、打刻の修正の申請と、多段の承認、承認ルートの設定（部署ごと＋社員ごとの例外）、代理承認（期間つきの代理人、管理者の代行）、休暇の申請（年次有給・欠勤・代休・特別休暇、全日・半日、期間つき）、時間外・休日労働の申請（事前も事後も可）と、確定した申請（休暇・時間外・休日労働）の取消の申請、動作確認の画面までです。年次有給休暇の付与（管理者が候補を確認して実行）・残日数・年5日の取得義務の表示、月次の集計（日ごとの所定内・法定内残業・時間外・深夜・休日労働、週40時間・月60時間、休憩の自動控除、36協定の警告）、月の締め・再開（締めた時点の確定値を保存し、締めた月の打刻・申請の変更を断る）、時間外の申請と所定の勤務時間の重なりの検査、時間外・休日労働の申請と打刻の照合（承認の画面と月の締めの警告）、代休と休日労働のひもづけ（1件の休日労働に合計1日まで、期限は設定。代休を取っても休日労働の割増賃金は残る）、簡易な給与計算（給与の設定、割増・欠勤・遅刻早退の控除、社会保険・源泉税のサンプル計算、管理者の画面で計算・確定。確定した月は再開できない）までです。給与明細（確定した月を、本人は自分の分だけ画面と PDF で、管理者は社員ごと・全員分の PDF で。会社負担は載せない。日本語フォントを同梱）までです。基幹側への連携（給与の仕訳）は次の段階です。

## 技術

Java 21、Spring Boot 3.5、Thymeleaf、Spring Security、JPA、Flyway、PostgreSQL、Maven（Maven Wrapper）。テストは JUnit 5 と Testcontainers。

## 前提

- JDK 21
- Docker（PostgreSQL の起動と、テスト（Testcontainers）に使う）

Maven は入れなくて構いません（`mvnw` が取得します）。

## 起動

リポジトリの直下で、PostgreSQL を起動します（ポート 5433）。

```
docker compose up -d attendance-db
```

`attendance/` で、アプリを起動します（デモ用の社員とデモログインを有効にする場合）。

```
cd attendance
ATTENDANCE_DEMO_ENABLED=true ./mvnw spring-boot:run          # Git Bash / Mac / Linux
$env:ATTENDANCE_DEMO_ENABLED="true"; ./mvnw spring-boot:run  # PowerShell
```

VS Code では、`基幹業務システム-勤怠` のようにこのリポジトリのフォルダを開き、F5 で「勤怠管理をデバッグ（Java）」を選ぶと、DB の起動とアプリの起動（デモ有効）を自動で行い、ブラウザーも開きます（Java 拡張機能が必要）。

`http://localhost:8081` を開き、「管理者でログイン」などのボタンで入れます。「管理者でログイン」すると、上のメニュー「マスタ」から社員・勤務区分・会社の休日を登録できます。右上の「パスワード変更」で自分のパスワードを変えられます。`/health` で、DB につながっているかと、マイグレーションの版を確認できます。

※ デモログインはローカルで試す専用です。公開する環境では有効にしないでください（既定は無効）。デモを無効にした環境では、`ATTENDANCE_BOOTSTRAP_ADMIN_PASSWORD` を指定して起動すると、最初の管理者（既定の社員番号 `admin`）ができます。ログインしたら、右上の「パスワード変更」で変えてください。

## 設定（環境変数）

| 名前 | 既定値 | 内容 |
|---|---|---|
| `SERVER_PORT` | 8081 | アプリのポート（基幹の 8080 と重ならない） |
| `ATTENDANCE_DB_URL` | `jdbc:postgresql://localhost:5433/attendance` | 接続先 |
| `ATTENDANCE_DB_USER` / `ATTENDANCE_DB_PASSWORD` | `attendance` / `attendance_local_dev` | 接続のユーザー（ローカル用の値） |
| `ATTENDANCE_DEMO_ENABLED` | `false` | デモ社員の作成とデモログイン |
| `ATTENDANCE_BOOTSTRAP_ADMIN_PASSWORD` | なし | 指定すると、最初の管理者を1人作る（デモ社員以外の社員が1人もいないときだけ。8〜64文字、UTF-8 で72バイト以内） |
| `ATTENDANCE_BOOTSTRAP_ADMIN_EMPLOYEE_NO` / `..._NAME` | `admin` / `管理者` | 最初の管理者の社員番号と氏名 |

## ビルドとテスト

```
cd attendance
./mvnw -B verify
```

コンパイルの警告はエラーになります。結合テストは Testcontainers で PostgreSQL を起動するので、Docker が動いている必要があります。CI（GitHub Actions の `java-attendance`）も同じコマンドです。

## 構成

| 場所 | 内容 |
|---|---|
| `src/main/java/jp/businesscore/attendance/employee` | 社員（エンティティ、リポジトリ、ログインのユーザー読み込み） |
| `.../security` | 認証の設定（社員番号とパスワードのフォームログイン、BCrypt） |
| `.../demo` | デモ社員の作成とデモログイン（有効にしたときだけ） |
| `.../workpattern`、`.../holiday` | 勤務区分、会社の休日（エンティティ・リポジトリ・サービス。値の検査はサービスで行う） |
| `.../account` | 本人のパスワード変更 |
| `.../punch` | 打刻（勤務の記録、サービス、`/punch` の画面。時刻は `Clock` で決める） |
| `.../request` | 申請と承認（申請・段・履歴、承認者の判定 `ApproverResolver`（本来の承認者・代理・代行の資格）、承認ルート `RouteProvider`、休暇の申請 `LeaveService`、時間外・休日労働の申請 `OvertimeService`、取消の申請 `CancelService`、勤務日の判定 `WorkCalendar`、`/requests`・`/approvals` の画面） |
| `.../paidleave` | 年次有給休暇（付与の記録、付与日数の表 `PaidLeaveRules`、付与から差し引く計算 `PaidLeaveLedger`、付与の候補・残日数・年5日 `PaidLeaveService`、`/paid-leave`・`/masters/paid-leave` の画面） |
| `.../summary` | 月次の集計（1日の計算 `DailyCalculator`、週40時間・月60時間 `MonthlyCalculator`、36協定の判定 `OvertimeLimits`、読み込み `SummaryService`、`/summary`・`/masters/summary` の画面） |
| `.../closing` | 月の締め・再開、確定値（`MonthClosingService`）、締めた月の変更を断る検査 `ClosingGuard`、`/masters/closing` の画面 |
| `.../labor` | 36協定の設定（特別条項の有無・年の起算月。`/masters/labor-agreement`） |
| `.../department`・`.../route` | 部署のマスタと、承認ルートの設定（社員の例外 → 部署 → 既定の順に適用。`ConfiguredRouteProvider`） |
| `.../delegation` | 代理人の登録・取消（期間つき）と `/delegations` の画面 |
| `.../master` | マスタ画面のコントローラーと入力（`/masters/**` は管理者だけ） |
| `.../web` | 画面のコントローラー（ログイン、ホーム、動作確認） |
| `src/main/resources/db/migration` | Flyway のマイグレーション（`V1__...sql`） |
| `src/main/resources/templates` | Thymeleaf の画面 |
