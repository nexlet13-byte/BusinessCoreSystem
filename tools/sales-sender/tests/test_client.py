"""送信（再試行・まとめ送り）のテスト。本物の通信はせず、httpx の MockTransport で受け口を真似る。"""

import json
from datetime import date
from decimal import Decimal

import httpx
import pytest

from sales_sender.client import SendError, chunks, send_lines
from sales_sender.models import SalesLine


def line(no: int) -> SalesLine:
    """テスト用の明細を作る。"""
    return SalesLine(
        slip_number="SL1", line_no=no, sales_date=date(2027, 5, 10), customer_code="C1", customer_name="会社",
        product_code="P1", product_name="商品", quantity=Decimal("1.5"), unit="個", unit_price=Decimal(100),
        amount=Decimal(150), tax_category="Standard", tax_rate=Decimal("0.1"), tax_adjustment=Decimal(0),
        is_reversal=False, is_tax_inclusive=False, gross_amount=Decimal(150),
    )  # fmt: skip


def ok(request: httpx.Request) -> httpx.Response:
    """受け口の代わり：受け取った件数を全部「登録」として返す。"""
    count = len(json.loads(request.content)["lines"])
    return httpx.Response(200, json={"accepted": count, "duplicates": 0})


def send(lines: list[SalesLine], handler, **options):
    """MockTransport と待ち時間なしで send_lines を呼ぶ。"""
    waits: list[float] = []
    result = send_lines(
        lines, "http://test", "key", transport=httpx.MockTransport(handler), sleep=waits.append, **options
    )
    return result, waits


def test_件数ごとのかたまりに分ける() -> None:
    assert [len(x) for x in chunks([line(i) for i in range(1, 6)], 2)] == [2, 2, 1]


def test_まとめて送り_件数を合計する() -> None:
    sent: list[httpx.Request] = []

    def handler(request: httpx.Request) -> httpx.Response:
        sent.append(request)
        return ok(request)

    result, _ = send([line(i) for i in range(1, 6)], handler, batch_size=2)

    assert (result.accepted, result.duplicates) == (5, 0)
    assert len(sent) == 3
    assert sent[0].headers["X-API-Key"] == "key"
    assert sent[0].url.path == "/sales"


def test_金額は文字列で送る() -> None:
    bodies: list[dict] = []

    def handler(request: httpx.Request) -> httpx.Response:
        bodies.append(json.loads(request.content))
        return ok(request)

    send([line(1)], handler)

    sent = bodies[0]["lines"][0]
    assert sent["quantity"] == "1.5"
    assert sent["sales_date"] == "2027-05-10"


def test_サーバーのエラーは待って再試行し_直れば成功にする() -> None:
    calls = {"count": 0}

    def handler(request: httpx.Request) -> httpx.Response:
        calls["count"] += 1
        return httpx.Response(503) if calls["count"] < 3 else ok(request)

    result, waits = send([line(1)], handler, retries=3)

    assert result.accepted == 1
    assert waits == [1, 2]


def test_再試行しても直らなければ失敗にする() -> None:
    with pytest.raises(SendError, match="3 回試しました"):
        send([line(1)], lambda request: httpx.Response(500), retries=3)


def test_通信できないときも再試行する() -> None:
    def handler(request: httpx.Request) -> httpx.Response:
        raise httpx.ConnectError("接続できません")

    with pytest.raises(SendError, match="通信できません"):
        send([line(1)], handler, retries=2)


def test_入力やAPIキーの誤りは再試行しない() -> None:
    calls = {"count": 0}

    def handler(request: httpx.Request) -> httpx.Response:
        calls["count"] += 1
        return httpx.Response(401, text="NG")

    with pytest.raises(SendError, match="401"):
        send([line(1)], handler, retries=3)

    assert calls["count"] == 1
