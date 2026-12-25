# sales-sender（売上明細の連携ツール）

基幹システムが出力した**売上明細 CSV**を読み、検証して、**WebAPI へ送る**小さなツールです。
動作確認用に、受け取る側の WebAPI（`receiver/`、FastAPI）も入れています。

```mermaid
flowchart LR
    kikan["基幹システム<br/>出荷・売上 → 売上明細CSV"] -->|CSV ファイル| sender["sales_sender<br/>読む・検証する・送る"]
    sender -->|"POST /sales（X-API-Key）"| receiver["receiver<br/>受け取って記録する"]
```

## できること

- CSV の見出し・日付・数値・重複をまとめて検証する（誤りは**行番号つき**で全部表示）。
- 明細を 500 件ずつ JSON で送る。通信エラーとサーバーエラーは**再試行**（1・2・4 秒と待ちを倍にする）。
- 同じ CSV を**再送しても二重に登録されない**（受け口が伝票番号＋行番号で判定する）。
- `--dry-run` で、送らずに検証だけできる。

## 準備（初回だけ）

Python 3.12 以上が必要です。仮想環境を作って、ライブラリを入れます（PowerShell。管理者ではなく、通常の PowerShell で）。

```powershell
cd "このフォルダのパス\tools\sales-sender"
py -m venv .venv
.\.venv\Scripts\python.exe -m pip install -r requirements.txt
```

仮想環境を有効にする `Activate.ps1` は、PowerShell の実行ポリシーで止められることがあるので使いません。
以降は、仮想環境の Python を `.\.venv\Scripts\python.exe` と直接呼びます（`python` と書いてあるところは、これに読み替えます）。

## 動かし方

1. **受け口を起動する**（ターミナル1）

    ```powershell
    $env:RECEIVER_API_KEY = "好きな文字列"
    .\.venv\Scripts\python.exe -m uvicorn receiver.app:create_app_from_env --factory
    ```

2. **基幹システムから CSV を出力する**：「出荷・売上」の一覧で売上日の期間を選び、「売上明細CSV」を押す。
   手元で試すだけなら `tests/data/sales_detail.csv` も使えます。

3. **送る**（ターミナル2）

    ```powershell
    $env:SALES_SENDER_API_KEY = "受け口と同じ文字列"
    .\.venv\Scripts\python.exe -m sales_sender 売上明細.csv --dry-run   # まず検証だけ
    .\.venv\Scripts\python.exe -m sales_sender 売上明細.csv              # 送る
    ```

    受け取った内容は `received/sales.jsonl` に追記されます。同じ CSV をもう一度送ると「登録済みのため除外」になります。

### 終了コード

| 値 | 意味 |
|---|---|
| 0 | 成功 |
| 1 | CSV の誤り（ファイルが開けない場合も） |
| 2 | 設定の不足（API キーなど） |
| 3 | 送信の失敗 |

### 設定（環境変数）

| 名前 | 使う側 | 内容 |
|---|---|---|
| `SALES_SENDER_API_KEY` | 送信ツール | 受け口の API キー（必須） |
| `SALES_SENDER_URL` | 送信ツール | 受け口の URL（省略時 `http://127.0.0.1:8000`。`--url` でも指定できる） |
| `RECEIVER_API_KEY` | 受け口 | 受け付ける API キー（必須） |
| `RECEIVER_DATA_FILE` | 受け口 | 保存先（省略時 `received/sales.jsonl`） |

API キーはコードやリポジトリに書かず、環境変数で渡します。

## テスト

```powershell
.\.venv\Scripts\python.exe -m pytest
```

## 構成

```text
sales_sender/
  models.py   売上明細1行（dataclass、金額は Decimal）
  reader.py   CSV の読み込みと検証（標準ライブラリだけ）
  client.py   WebAPI への送信（httpx、再試行）
  config.py   環境変数から設定を読む
  cli.py      コマンドライン（argparse、logging、終了コード）
receiver/
  app.py      受け口（FastAPI、pydantic で入力チェック、JSON Lines に追記）
tests/        pytest（本物の通信はせず、MockTransport と TestClient で試す）
```

## このツールで使っている Python の慣習

| 慣習 | 使っている場所 |
|---|---|
| 型ヒント | すべての関数の引数と戻り値 |
| `dataclass`（`frozen=True`） | `models.py`（変更できない値のまとまり） |
| `Decimal` | 金額と数量（float は小数の誤差が出るため使わない） |
| `pathlib.Path` | ファイルの扱い |
| 仮想環境（venv）と `requirements.txt` | 準備の手順 |
| 環境変数で設定、秘密はコードに書かない | `config.py`、`receiver/app.py` |
| `logging`（`print` を使わない） | `cli.py`、`client.py` |
| `argparse`、終了コード | `cli.py` |
| 例外は専用のクラスにして、呼ぶ側で受ける | `CsvFormatError`、`SendError`、`ConfigError` |
| 依存を引数で差し替えられる形（テストしやすい） | `send_lines(transport=, sleep=)`、`create_app(api_key, data_file)` |
| `pytest`（`parametrize`、`fixture`、`monkeypatch`） | `tests/` |
| docstring（Google スタイル） | すべての公開関数・クラス |

## 基幹側との約束

CSV の列の見出しは、基幹システムの `SalesDetailCsvService.Header` と同じです（`reader.py` の `EXPECTED_HEADER`）。
どちらかを変えるときは、両方を直してください。

末尾の「単価の基準」（税込／税抜）と「基準の金額」は、内税（税込単価）の行のための列です。「金額（税抜）」は、内税の行でも税抜額で出ます。

最後の「元伝票番号」は、赤伝の行は取り消した元の伝票の番号、返品・調整の行は行に指定した元の伝票の番号（なければ空）です。受け口（`receiver`）にも `original_slip_number` として送ります（なくても受け取れます）。
