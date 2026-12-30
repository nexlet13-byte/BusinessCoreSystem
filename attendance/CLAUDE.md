# 勤怠管理システム（Java）— 作業の決まり

設計：`docs/design/11-attendance.md`。段階：J0 設計書 → J1 骨組み → J2 マスタ・打刻 → J3 申請・承認 → J4 月次集計 → J5 簡易給与 → J6 基幹側の API → J7 連携 → J8（任意）弥生 CSV。**1段階＝1ブランチ＝1PR**。

## 利用者
- 回答は日本語。簿記 2級→1級を勉強中（会計の説明は簡潔に、仕訳で示す）。C#/ASP.NET の経験は豊富、Java は未確認なので、Spring の用語は最初に短く説明する。

## 方針
- 基幹とは DB を共有しない。基幹への書き込みは API だけ。勘定科目の決定は基幹側（勤怠は金額の内訳だけを送る）。社員別の明細は送らない。
- **DB に外部キー制約は作らない**（データの保守のため。基幹と同じ）。関係は設計書の ER 図と表に書き、新しい関係を足したら `docs/sql/attendance-check-references.sql` にも足す（`AttendanceReferencesTest` が確かめる）。
- 本格的な給与計算は範囲外（あとで判断）。法令の数字（割増率・36協定・社会保険の率）は、実装の前に厚生労働省などの公式資料で確かめる。

## 作業のしかた
- 別の worktree で作業する。大きな作業はプランモードで計画してから。
- コメントは必須：Java は日本語の Javadoc（クラス・メソッド・フィールド、`@param`・`@return`）。SQL・設定ファイルも必要に応じて。
- コンパイルの警告はエラー扱い（`-Xlint:all,-processing -Werror`。注釈処理の警告だけ除く）。テストは JUnit 5、DB は Testcontainers、規則（勤務時間）は境界値の単体テスト。
- コミットの最後に `Co-Authored-By: Claude Sonnet 5.5 <noreply@anthropic.com>`。
- push の前に、必ず利用者に聞く。PR は利用者が作成・マージする（タイトルと説明は日本語のコードブロックで渡す）。
- 大きめの PR は、push の前に Opus でレビュー → 指摘を示して承認を待つ → 修正 → 全テスト再実行 → ミューテーションテスト。
- PR がマージ済みか確かめる前に、ブランチを消さない。
- 前の勤務先の情報は文書に書かない。利用者のメールアドレスは外部に送らない。

## コマンド
- テスト：`cd attendance && ./mvnw -B verify`（Docker 必須）
- 起動：`docker compose up -d attendance-db` → `ATTENDANCE_DEMO_ENABLED=true ./mvnw spring-boot:run`（http://localhost:8081）
