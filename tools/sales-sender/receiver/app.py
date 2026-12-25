"""売上明細を受け取る WebAPI。

実際の連携先（会計システムなど）の代わりに、受け取った明細を JSON Lines のファイルへ追記する。
同じ明細（伝票番号と行番号）を再び受け取っても、二重には記録しない（冪等）。

起動::

    RECEIVER_API_KEY=任意の文字列 uvicorn receiver.app:create_app_from_env --factory
"""

import json
import logging
import os
import secrets
import threading
from datetime import date
from decimal import Decimal
from pathlib import Path
from typing import Annotated

from fastapi import Depends, FastAPI, Header, HTTPException, status
from pydantic import BaseModel, Field

logger = logging.getLogger(__name__)


class SalesLineIn(BaseModel):
    """受け取る売上明細の1行。sales_sender.models.SalesLine と同じ項目。"""

    slip_number: str = Field(min_length=1)
    line_no: int = Field(ge=1)
    sales_date: date
    customer_code: str = Field(min_length=1)
    customer_name: str = Field(min_length=1)
    product_code: str
    product_name: str
    quantity: Decimal
    unit: str
    unit_price: Decimal
    amount: Decimal
    tax_category: str = Field(min_length=1)
    tax_rate: Decimal = Field(ge=0, le=1)
    tax_adjustment: Decimal
    is_reversal: bool
    is_tax_inclusive: bool = False
    basis_amount: Decimal | None = None
    original_slip_number: str = ""


class SalesBatch(BaseModel):
    """1回の送信（明細のかたまり）。"""

    lines: list[SalesLineIn] = Field(min_length=1, max_length=1000)


class SalesStore:
    """受け取った明細を JSON Lines のファイルに記録する。

    再起動しても重複を判定できるよう、起動時にファイルから記録済みのキーを読み込む。
    複数のリクエストが同時に来ても壊れないよう、書き込みはロックで順番にする。
    """

    def __init__(self, path: Path) -> None:
        self._path = path
        self._lock = threading.Lock()
        self._keys: set[tuple[str, int]] = set()
        if path.exists():
            for text in path.read_text(encoding="utf-8").splitlines():
                record = json.loads(text)
                self._keys.add((record["slip_number"], record["line_no"]))

    def add(self, lines: list[SalesLineIn]) -> tuple[int, int]:
        """明細を記録する。戻り値は（新しく記録した件数、記録済みのため除いた件数）。"""
        with self._lock:
            new = []
            for line in lines:
                key = (line.slip_number, line.line_no)
                if key not in self._keys:
                    self._keys.add(key)
                    new.append(line)
            if new:
                self._path.parent.mkdir(parents=True, exist_ok=True)
                with self._path.open("a", encoding="utf-8") as file:
                    for line in new:
                        file.write(line.model_dump_json() + "\n")
            return len(new), len(lines) - len(new)


def create_app(api_key: str, data_file: Path) -> FastAPI:
    """受け口のアプリを作る。API キーと保存先を引数にしているのは、テストで差し替えるため。"""
    app = FastAPI(title="売上明細の受け口（動作確認用）")
    store = SalesStore(data_file)

    def check_api_key(x_api_key: Annotated[str | None, Header()] = None) -> None:
        """X-API-Key ヘッダーが正しいか確かめる。比較の時間から中身を推測されないよう compare_digest を使う。"""
        if x_api_key is None or not secrets.compare_digest(x_api_key.encode(), api_key.encode()):
            raise HTTPException(status.HTTP_401_UNAUTHORIZED, "API キーが正しくありません。")

    @app.get("/health")
    def health() -> dict[str, str]:
        """死活確認。API キーは要らない。"""
        return {"status": "ok"}

    @app.post("/sales", dependencies=[Depends(check_api_key)])
    def receive(batch: SalesBatch) -> dict[str, int]:
        """売上明細を受け取って記録する。"""
        accepted, duplicates = store.add(batch.lines)
        logger.info("受信 %d 件（登録 %d 件、登録済み %d 件）", len(batch.lines), accepted, duplicates)
        return {"accepted": accepted, "duplicates": duplicates}

    return app


def create_app_from_env() -> FastAPI:
    """環境変数から設定を読んで、受け口を作る（uvicorn の --factory で使う）。

    RECEIVER_API_KEY は必須。RECEIVER_DATA_FILE は保存先（省略時は received/sales.jsonl）。
    """
    api_key = os.environ.get("RECEIVER_API_KEY", "").strip()
    if not api_key:
        raise RuntimeError("環境変数 RECEIVER_API_KEY を設定してください。")
    return create_app(api_key, Path(os.environ.get("RECEIVER_DATA_FILE", "received/sales.jsonl")))
