# 処理詳細：請求締め

[詳細設計：請求締め](invoice-closing.md) の処理を、メソッドごとの手順まで分解した資料です。画面、テーブル更新、エラーメッセージ（E-01〜E-10）は詳細設計を参照してください。

## 0. 呼び出しの関係

```text
InvoicesController
├─ Closing（GET）                      → P1
│    └─ ClosingService.PreviewAsync    → P2
│         ├─ 請求先の取得                 S1
│         ├─ 共通情報の読み込み            S2
│         ├─ 締日の判定                   S3
│         ├─ 対象の伝票・入金             S4
│         ├─ 前回の請求書                 S5
│         ├─ ClosingSummary.Calculate  → P4
│         └─ 入金予定日                   S6
├─ Close（POST）                       → P3
│    └─ ClosingService.CloseAsync      → P3
│         ├─ S1, S2, S4, S5, S6
│         ├─ ClosingSummary.Calculate  → P4
│         └─ Invoice.Close             → P5
└─ Cancel（POST）                      → P6
     └─ ClosingService.CancelAsync     → P6
          └─ Invoice.Cancel            → P6
```

## P1. 締めの画面を表示する

`InvoicesController.Closing(DateOnly? closingDate, string? customerCodeFrom, string? customerCodeTo)`

| 手順 | 処理 |
|---|---|
| 1 | 権限「請求：登録・変更」がなければ、アクセス拒否の画面 |
| 2 | 締日の欄の値を決める。`closingDate` があればその値、なければ今日（日本時間） |
| 3 | `customerCodeFrom`・`customerCodeTo` が空でなければ、得意先を検索して名称を表示する（無効な得意先も対象。見つからなければ名称は空） |
| 4 | **`closingDate` がない場合**：一覧なしで画面を表示して終了（開いた直後） |
| 5 | **`closingDate` がある場合**：`PreviewAsync`（P2）を呼ぶ |
| 6 | `DomainException` が出たら、メッセージを画面上部に表示する（一覧なし） |

## P2. 締める対象を作る

`ClosingService.PreviewAsync(DateOnly closingDate, string? customerCodeFrom, string? customerCodeTo)`

戻り値：`ClosingCandidate`（一覧の1行）の並び。DB は更新しない。

```text
1. from, to ← customerCodeFrom, customerCodeTo を正規化（全角→半角、前後の空白を除去、大文字。null は空文字）
2. ranged ← from か to が空でない                // 範囲の指定があるか
   single ← from が空でなく、to と同じ           // 1社の指定か
3. customers ← 請求先になる得意先（S1）。from があれば Code ≧ from、to があれば Code ≦ to に絞る。コード順
4. ranged かつ customers が0件：
     from と to を入れ替えると得意先がある → 例外 E-11     // 指定の順が逆。前後は DB の並び順で判定
     それ以外                             → 例外 E-01
5. 共通情報を読み込む（S2）
6. customers の各 customer について：
   6-1. isClosingDay ← 締日の判定（S3）
   6-2. !ranged かつ !isClosingDay → この得意先を飛ばす
   6-3. target ← 対象の伝票・入金（S4）
   6-4. last   ← 前回の請求書（S5）
   6-5. summary ← Calculate(last の今回請求額（なければ0）, target.伝票, target.入金, 端数処理)   // P4
   6-6. hasActivity ← 伝票が1件以上
                      または 入金が1件以上
                      または（都度締めでない かつ summary.今回請求額 ≠ 0）
   6-7. !hasActivity かつ（!single または 無効な得意先） → この得意先を飛ばす
   6-8. blocked（締められない理由）を決める。上から順に、最初に当てはまったもの
          !hasActivity                               → "締める売上・入金・残高がありません。"
          日付締め かつ last の締日 ≧ closingDate      → "yyyy/MM/dd まで締め済みです。"
          それ以外                                    → なし
   6-9. warning ← isClosingDay なら なし、そうでなければ "この得意先の締日ではありません（臨時の締めになります）。"
   6-10. 行を追加（得意先、締め方の表示名、伝票の枚数、summary、入金予定日（S6）、warning、blocked）
7. 行の並びを返す
```

画面では、`blocked` がある行はチェックできません。`blocked` も `warning` もなければ、初めからチェックします（臨時締めの行はチェックしません）。`warning` は `blocked` がない行だけに表示します。

## P3. 締める

### Controller

`InvoicesController.Close(DateOnly closingDate, int[] customerIds, string? customerCodeFrom, string? customerCodeTo)`

| 手順 | 処理 |
|---|---|
| 1 | 権限「請求：登録・変更」がなければ、アクセス拒否 |
| 2 | 入力の形式エラー（締日が日付として読めないなど）があれば、手順4へ |
| 3 | `CloseAsync` を呼ぶ |
| 4 | **失敗**（形式エラー、`DomainException`、`ConcurrencyException`）：メッセージを持って、同じ締日・請求先の締めの画面へリダイレクト（一覧は最新の状態で作り直される） |
| 5 | **成功**：「締めました。請求書 n 件を発行しました。」を持って、発行の結果画面（`Closed`）へリダイレクト。作った請求書の Id を渡す |

結果画面は、渡された Id の請求書を番号順に表示し、締め取消でないものを `BatchPdf` で1つの PDF にします。`CreatePdfAsync` は、請求書ごとに印字内容を組み立てて（`BuildAsync`）、まとめて描画します。

### Service

`ClosingService.CloseAsync(DateOnly closingDate, IReadOnlyCollection<int> customerIds)`

戻り値：作った請求書の Id の並び。

```text
 1. customerIds が0件 → 例外 E-02
 2. 共通情報を読み込む（S2）
 3. customers ← 請求先になる得意先（S1）のうち、Id が customerIds にあるもの。コード順
 4. customers の件数 ≠ customerIds の重複を除いた件数 → 例外 E-03
 5. accounts ← 勘定科目の Id（売掛金、仮受消費税）
 6. created ← 空
 7. customers の各 customer について：
    7-1. target ← 対象の伝票・入金（S4。更新するので追跡ありで取得）
    7-2. last   ← 前回の請求書（S5。追跡あり）
    7-3. last があれば、更新日時を「変更あり」にする          // 排他：同時の取消を検出する
    7-4. previous ← last の今回請求額（なければ0）
    7-5. perTransaction ← 都度締めか
    7-6. 日付締め かつ last の締日 ≧ closingDate → 例外 E-04
    7-7. 伝票0件 かつ 入金0件 かつ（previous = 0 または perTransaction） → 例外 E-05
    7-8. 請求書にまとめる単位（groups）を作る
           perTransaction かつ 伝票が1件以上 → 伝票1件ごとに1組（日付＝伝票の請求日）
           それ以外                          → 全伝票で1組（日付＝closingDate）
    7-9. receipts ← target の入金、lastDate ← last の締日
    7-10. groups の各（date, slips）について：
          a. invoiceDate ← 日付締め：date
                           都度締め：次の3つのうち一番後の日
                                     ・date
                                     ・lastDate（なければ date）
                                     ・receipts の入金日の最大（なければ date）
          b. summary ← Calculate(previous, slips, receipts, 端数処理)          // P4
          c. summary.調整額 ≠ 0 なら、仕訳番号を採番
          d. 請求番号を採番
          e. periodFrom ← 都度締め：date ／ 日付締め：lastDate の翌日（なければ null）
          f. invoice ← Invoice.Close(...)                                    // P5
             入金予定日は invoiceDate から計算する（S6）
             請求書に印字するマスタの内容を、invoice に保存する
          g. invoice を追加し、created に加える
          h. 次の組のために引き継ぐ
               previous ← invoice の今回請求額
               lastDate ← invoiceDate
               receipts ← 空                     // 入金は最初の1枚だけ
 8. 保存する（SaveChanges は1回）
      同時更新を検出                     → 例外 E-07
      一意制約（請求先, 締日）の違反       → 例外 E-08
 9. created の Id を返す
```

ループの途中で例外が出た場合は、保存前なので何も登録されません（採番した番号は欠番になります）。

手順3では締日かどうかを確認しません。締日でない日付の臨時の締めも、同じ処理です。

## P4. 請求額を計算する

`ClosingSummary.Calculate(decimal previousAmount, slips, receipts, RoundingMode rounding)`

DB を使わない計算だけの処理です。P2 と P3 の両方が使います。

```text
1. perInvoice ← 計算単位が「請求単位」の伝票の、税の内訳の行
   others     ← それ以外（伝票単位・明細単位）の伝票の、税の内訳の行
2. computed ← perInvoice を（税区分, 税率）でまとめ、組ごとに
                 税抜 ＝ Σ税抜金額
                 税額 ＝ 端数処理(税抜 × 税率) ＋ Σ消費税調整額
3. stored ← others を（税区分, 税率）でまとめ、組ごとに
                 税抜 ＝ Σ税抜金額
                 税額 ＝ Σ伝票の消費税
4. taxes ← computed と stored を、（税区分, 税率）でもう一度まとめる。税率の高い順
5. 消費税の根拠
      伝票がない、または すべて請求単位 → 請求単位
      すべて伝票単位                    → 伝票単位
      それ以外                          → その他
6. 返す値
      前回請求額 ＝ previousAmount
      入金額     ＝ Σ入金の合計
      今回売上額 ＝ Σ伝票の税抜金額
      消費税     ＝ Σ taxes の税額
      調整額     ＝ Σ computed の税額 − Σ perInvoice の伝票の消費税
      （繰越額 ＝ 前回請求額 − 入金額、今回請求額 ＝ 繰越額 ＋ 今回売上額 ＋ 消費税）
```

**端数処理**は、絶対値に対して切り捨て・四捨五入・切り上げを行い、符号を戻します（例：切り捨てで -10.5 → -10）。

### 計算例：計算単位が混ざる場合

切り捨て、税率はすべて10%、前回請求額 50,000、入金 30,000。

| 伝票 | 計算単位 | 税抜 | 伝票の消費税 |
|---|---|---|---|
| A | 請求単位 | 105 | 10 |
| B | 請求単位 | 105 | 10 |
| C | 伝票単位 | 105 | 10 |

| 手順 | 結果 |
|---|---|
| computed（A＋B） | 税抜 210、税額 21 |
| stored（C） | 税抜 105、税額 10 |
| taxes | 税抜 315、税額 31 |
| 調整額 | 21 −（10＋10）＝ **1** |
| 今回請求額 | 50,000 − 30,000 ＋ 315 ＋ 31 ＝ **20,346** |

## P5. 請求書を作る

`Invoice.Close(番号, 請求先, 締日, 期間の開始日, 入金予定日, 都度締めか, summary, slips, receipts, 調整仕訳の作り方)`

| 手順 | 処理 |
|---|---|
| 1 | 伝票を確認する。1件でも次に当てはまれば例外 E-06：請求済み／請求日がない／請求日が締日より後／請求先が違う／状態が「売上計上」「赤伝で取消済み」以外 |
| 2 | 入金を確認する。1件でも次に当てはまれば例外 E-06：請求済み／入金日が締日より後／請求先が違う |
| 3 | 引数と summary の値で請求書を作る（状態は「発行」） |
| 4 | 調整額 ≠ 0 なら、調整仕訳を作って持たせる（借方：売掛金／貸方：仮受消費税、金額は調整額） |
| 5 | 各伝票と各入金に、この請求書を関連づける |

手順1・2は、抽出条件（S4）が正しければ起きません。抽出に漏れがあっても誤った請求書を作らないための、二重の確認です。

## P6. 締めを取り消す

### Controller

`InvoicesController.Cancel(int id, string rowVersion)`

| 手順 | 処理 |
|---|---|
| 1 | 権限「請求：取消」がなければ、アクセス拒否 |
| 2 | `CancelAsync` を呼ぶ |
| 3 | 成功：「締めを取り消しました。売上と入金は未請求に戻りました。」／失敗：エラーメッセージ |
| 4 | どちらも、請求書の詳細へリダイレクト |

### Service とドメイン

`ClosingService.CancelAsync(int invoiceId, string rowVersion)`

```text
1. invoice ← Id で取得（調整仕訳とその明細も）。なければ「見つからない」エラー
2. last ← この請求先の前回の請求書（S5）
3. invoice が「発行」で、last が invoice でない → 例外 E-09        // 新しい請求書がある
4. slips    ← InvoiceId がこの請求書の伝票
   receipts ← InvoiceId がこの請求書の入金
5. 調整仕訳があれば、仕訳番号を採番
6. invoice.Cancel(slips, receipts, 赤仕訳の作り方)
      6-1. 状態が「発行」でない → 例外 E-10
      6-2. 状態を「締め取消」にする
      6-3. 調整仕訳があれば、赤仕訳を作る（日付＝この請求書の締日、摘要＝"締めの取消 {請求番号}"）
      6-4. 伝票と入金の請求書の関連を外す（未請求に戻る）
7. 排他の照合に、画面が持っていた rowVersion を使う
8. 保存する。同時更新を検出 → 例外 E-07
```

## 共通の処理

### S1. 請求先になる得意先

```sql
SELECT * FROM Customers c
WHERE c.BillingCustomerId IS NULL
   OR EXISTS (SELECT 1 FROM SalesSlips s
              WHERE s.BillingCustomerId = c.Id AND s.InvoiceId IS NULL
                AND s.BillingDate IS NOT NULL AND s.Status IN (/* 売上計上, 赤伝で取消済み */))
   OR EXISTS (SELECT 1 FROM Receipts r
              WHERE r.CustomerId = c.Id AND r.InvoiceId IS NULL)
   OR (/* その得意先の売掛金の 借方 − 貸方 の合計 */) <> 0
```

SQL は条件を示すためのものです（実装は LINQ）。S4・S5 も同じです。

### S2. 共通情報

- 会社情報（1件目）
- 休日の一覧

請求先ごとの端数処理は、得意先の設定 → 会社の設定 → 既定値の順で決めます。

### S3. 締日の判定

指定した日以降で一番近いその得意先の締日が、指定した日と同じなら「締日」です。都度締めは常に締日です。

| 締め方 | 指定した日 | 判定 |
|---|---|---|
| 20日締め | 2026/12/20 | 締日 |
| 20日締め | 2026/12/21 | 締日でない（次は 2027/01/20） |
| 末日締め | 2027/02/28 | 締日 |
| 10日・20日・末日締め | 2026/12/10 | 締日 |
| 都度締め | どの日でも | 締日 |

### S4. 対象の伝票・入金

```sql
SELECT * FROM SalesSlips               -- 税の内訳も取得
WHERE BillingCustomerId = @請求先 AND InvoiceId IS NULL
  AND BillingDate IS NOT NULL AND BillingDate <= @締日
  AND Status IN (/* 売上計上, 赤伝で取消済み */)
ORDER BY BillingDate, SlipNumber;

SELECT * FROM Receipts
WHERE CustomerId = @請求先 AND InvoiceId IS NULL AND ReceiptDate <= @締日
ORDER BY ReceiptDate, ReceiptNumber;
```

### S5. 前回の請求書

```sql
SELECT TOP 1 * FROM Invoices
WHERE CustomerId = @請求先 AND Status = 1 /* 発行 */
ORDER BY ClosingDate DESC, InvoiceNumber DESC;
```

### S6. 入金予定日

```text
1. 支払条件が「締日の n 日後」 → 締日 ＋ n 日
   それ以外                   → 締日の月 ＋ nか月 の、指定した日（末日指定はその月の末日）
2. 調整方法 ← 得意先の設定 → 会社の設定 → 翌営業日
3. 調整しない → 1 の日付のまま
4. 土曜・日曜・休日でなくなるまで、1日ずつ前（または後）にずらす
5. 結果が締日より前なら、1 の日付から後ろにずらし直す
```

| 締日 | 支払条件 | 調整 | 結果 |
|---|---|---|---|
| 2026/11/20 | 翌月10日 | 翌営業日 | 2026/12/10（木） |
| 2026/12/31 | 翌月末日 | 翌営業日 | 2027/02/01（月）※1/31 が日曜 |
| 2026/12/31 | 翌月末日 | 前営業日 | 2027/01/29（金） |

## パターン一覧

テストや動作確認で使う、条件と結果の組み合わせです。「前回」は前回の請求書を指します。

### まとめて締める（請求先を指定しない）

| No | 締め方 | 指定日 | 未請求の伝票・入金 | 前回の請求額 | 一覧 |
|---|---|---|---|---|---|
| 1 | 日付 | 締日でない | − | − | 出ない |
| 2 | 日付 | 締日 | あり | − | 出る |
| 3 | 日付 | 締日 | なし | 0でない | 出る（繰越だけの請求書になる） |
| 4 | 日付 | 締日 | なし | 0 | 出ない |
| 5 | 都度 | 任意 | あり | − | 出る |
| 6 | 都度 | 任意 | なし | − | 出ない |

### 1社を指定して締める

| No | 締め方 | 条件 | 一覧の表示 | 締められるか |
|---|---|---|---|---|
| 7 | 日付 | 締日でない、対象あり | 注意「臨時の締め」 | ○ |
| 8 | 日付 | 前回の締日が指定日以降 | 「まで締め済みです」 | × |
| 9 | どちらも | 締めるものがない | 「締める売上・入金・残高がありません」 | × |
| 10 | − | 請求先を持つ得意先を指定（残高などがない） | エラー E-01 | − |

### 作られる請求書

| No | 締め方 | 対象 | 請求書 |
|---|---|---|---|
| 11 | 日付 | 伝票3件、入金1件 | 1枚 |
| 12 | 都度 | 伝票3件、入金1件 | 3枚（入金は1枚目） |
| 13 | 都度 | 伝票0件、入金1件 | 1枚 |
