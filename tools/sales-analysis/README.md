# sales-analysis（売上分析ツール）

基幹システムが出力した**売上明細 CSV**を読み、**月別の推移・前年同月比・ABC 分析**を、グラフつきの HTML レポートにするツールです（pandas + matplotlib）。

```mermaid
flowchart LR
    kikan["基幹システム<br/>売上明細CSV"] -->|CSV ファイル| tool["sales_analysis<br/>読む・検証する・集計する"]
    tool --> html["report.html<br/>グラフと表"]
    tool --> csv["monthly.csv<br/>abc_customers.csv<br/>abc_products.csv"]
```

## できること

- CSV の見出し・日付・数値・重複をまとめて検証する（誤りは**ファイル名と行番号つき**で全部表示）。複数のファイルを続けて読める。
- **月別の推移**：売上金額・伝票数（基幹の売上集計と同じく、赤伝は 1 件を引く）・明細数、前年同月比（前年同月がないか 0 以下の月は空）、3 か月移動平均、次月の見込み（直近 3 か月の平均。あくまで目安）。
- **ABC 分析**（得意先別・商品別）：金額の大きい順に累積構成比を出し、A＝累積 70% まで、B＝90% まで、C＝残り（`--abc-a`、`--abc-b` で変えられる）。
- **マイナスの率**：マイナスの金額（返品・値引き）の合計 ÷ プラスの金額の合計（全体と月ごと）。赤伝（訂正・取消）の行と、赤伝が取り消した元の伝票の行は、打ち消し合うので計算から除く（CSV の「元伝票番号」で元の伝票を見つける）。概要には、赤伝の件数と金額を別に出す。

分析は**税抜の金額**で行います。返品・値引き・赤伝はマイナスの金額の行なので、足すだけで売上から引かれます。

## 準備（初回だけ）

Python 3.12 以上が必要です（PowerShell。通常の権限で）。

```powershell
cd "このフォルダのパス\tools\sales-analysis"
py -m venv .venv
.\.venv\Scripts\python.exe -m pip install -r requirements.txt
```

`Activate.ps1` は実行ポリシーで止められることがあるので使わず、`.\.venv\Scripts\python.exe` と直接呼びます。

## 使い方

1. 基幹システムの「出荷・売上」の一覧で期間を選び、「売上明細CSV」を押して出力する（前年比を見るには 13 か月以上の期間を出す。**最後は月末までそろえる**。月の途中までだと、その月の値が少なく出て、レポートに注意書きが付く）。複数のファイルを渡すときは、期間を重ねずに出力する（同じ伝票が 2 つのファイルにあると誤りになる）。
   手元で試すだけなら `tests/data/sales_small.csv` も使えます。
2. 実行する。

    ```powershell
    .\.venv\Scripts\python.exe -m sales_analysis 売上明細.csv --out-dir out
    .\.venv\Scripts\python.exe -m sales_analysis 2026上期.csv 2026下期.csv --abc-a 0.8 --abc-b 0.95
    ```

3. `out/report.html` をブラウザで開く。

### 出力

| ファイル | 内容 |
|---|---|
| `report.html` | 概要、月別の推移（グラフと表）、得意先別・商品別の ABC 分析（パレート図と表）。画像を埋め込むので 1 ファイルで完結する |
| `monthly.csv` | 月別の金額・伝票数・明細数・前年同月比・移動平均など |
| `abc_customers.csv`、`abc_products.csv` | 順位、コード、名前、金額、構成比、累積構成比、ランク（商品は数量も） |

CSV は BOM 付き UTF-8（Excel でそのまま開けます）。

### 終了コード

| 値 | 意味 |
|---|---|
| 0 | 成功 |
| 1 | CSV の誤り（文字コードを判別できない場合も）、ファイルが開けない、出力先に書けない（Excel で開いたまま、など）、分析できるデータがない |
| 2 | 引数の誤り（ランクの基準など） |

## 数字の見方

- ランクの境界：その行を足す**前**の累積が基準未満なら、その行までを同じランクに入れる（70% をまたぐ最大の得意先も A）。合計が 0 以下の行は構成比を出さず C にする。
- 得意先・商品は**コードで集計**し、名前は期間内で最も新しい売上日のものを使う（途中で名前が変わっても 1 行にまとまる。同じ日なら、読んだ順で後の行）。基幹の CSV の得意先名は、出力した時点のマスタの名前なので、出力した時期が違うファイルを混ぜると、新しい名前とは限らない。
- 商品コードが空の明細（調整行など）は「（商品なし）」としてまとめる。
- 商品の数量は、単位が違うものを足せないので単位ごとに出す（例：「180個」）。
- 金額は整数の円（絶対値が 1 兆円を超える値は誤りとして断る）、数量は `Decimal` で扱い、`float` による誤差を入れない（基準との比較も `Decimal`）。
- 数量は、足して 0 になった単位（出荷と返品が打ち消し合ったもの）は出さない。金額 0 の調整行の数量は、そのまま足される。
- 次月の見込みは直近 3 か月の平均だけの単純なものです。季節性などは見ていません。

## テスト

```powershell
.\.venv\Scripts\python.exe -m pytest
.\.venv\Scripts\python.exe -m ruff check .
.\.venv\Scripts\python.exe -m ruff format .   # 書式を整える（CI は --check で確かめる）
```

グラフの見た目は自動では確かめません（画像が作られることだけ確認）。日本語フォントは Yu Gothic、Meiryo、Noto Sans CJK JP などを順に探します。

## 構成

```text
sales_analysis/
  loader.py    CSV の読み込みと検証（誤りは行番号つきでまとめて報告）
  analysis.py  集計（月別、前年同月比、移動平均、ABC 分析）。pandas の純粋な関数
  report.py    HTML レポートと集計 CSV の出力（matplotlib）
  cli.py       コマンドライン（argparse、logging、終了コード）
tests/         pytest（tests/data に手で計算できる小さな CSV）
```

## このツールで使っている Python の慣習

| 慣習 | 使っている場所 |
|---|---|
| 型ヒント | すべての関数の引数と戻り値 |
| `dataclass`（`frozen=True`） | `analysis.py` の `Summary`、`Forecast`、`Analysis` |
| `Decimal` | 数量・単価・税率、ABC の基準との比較（金額は整数の円） |
| `pathlib.Path` | ファイルの扱い |
| 仮想環境（venv）と `requirements.txt` | 準備の手順 |
| `logging`（`print` を使わない） | `cli.py` |
| `argparse`、終了コード | `cli.py` |
| 専用の例外 | `CsvFormatError`、`AnalysisError` |
| 集計を入出力から分ける（純粋な関数） | `analysis.py` は DataFrame を受けて返すだけ |
| `pytest`（`parametrize`、`fixture`、`monkeypatch`、`caplog`） | `tests/` |
| docstring（Google スタイル） | 公開する関数・クラス（テストの補助関数は除く） |
| `ruff`（検査と書式。版を固定） | CI の `python-tools` ジョブ |

## 基幹側との約束

CSV の列の見出しは、基幹システムの `SalesDetailCsvService.Header` と同じです。
末尾の「単価の基準」（税込／税抜）と「基準の金額」は、内税（税込単価）の行のための列です。分析の金額は、今までどおり税抜（「金額（税抜）」）です。
最後の「元伝票番号」は、赤伝の行が取り消した元の伝票の番号です。マイナスの率の計算で、赤伝と元の伝票を除くために使います。
変えるときは、基幹の `SalesDetailCsvService.Header`、連携ツールの `sales_sender/reader.py`、このツールの `sales_analysis/loader.py` の **3 か所**を直してください。
