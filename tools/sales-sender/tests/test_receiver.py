"""受け口（FastAPI）のテスト。"""

import json
from pathlib import Path

import pytest
from fastapi.testclient import TestClient

from receiver.app import create_app

KEY = "test-key"
HEADERS = {"X-API-Key": KEY}


def payload(slip: str = "SL1", line_no: int = 1) -> dict[str, object]:
    """正しい明細1行分の JSON。"""
    return {
        "slip_number": slip, "line_no": line_no, "sales_date": "2027-05-10", "customer_code": "C1",
        "customer_name": "会社", "product_code": "P1", "product_name": "商品", "quantity": "1.5", "unit": "個",
        "unit_price": "100", "amount": "150", "tax_category": "Standard", "tax_rate": "0.1",
        "tax_adjustment": "0", "is_reversal": False, "is_tax_inclusive": False, "basis_amount": "150",
    }  # fmt: skip


@pytest.fixture
def data_file(tmp_path: Path) -> Path:
    """テストごとに別の保存先。"""
    return tmp_path / "sales.jsonl"


@pytest.fixture
def client(data_file: Path) -> TestClient:
    """受け口に話しかけるテスト用のクライアント。"""
    return TestClient(create_app(KEY, data_file))


def test_APIキーがないか違うと断る(client: TestClient) -> None:
    body = {"lines": [payload()]}

    assert client.post("/sales", json=body).status_code == 401
    assert client.post("/sales", json=body, headers={"X-API-Key": "wrong"}).status_code == 401


def test_受け取った明細をファイルに記録する(client: TestClient, data_file: Path) -> None:
    response = client.post(
        "/sales", json={"lines": [payload(line_no=1), payload(line_no=2)]}, headers=HEADERS
    )

    assert response.json() == {"accepted": 2, "duplicates": 0}
    saved = [json.loads(x) for x in data_file.read_text(encoding="utf-8").splitlines()]
    assert [x["line_no"] for x in saved] == [1, 2]


def test_同じ明細を再送しても二重に記録しない(client: TestClient, data_file: Path) -> None:
    body = {"lines": [payload(line_no=1), payload(line_no=2)]}
    client.post("/sales", json=body, headers=HEADERS)

    response = client.post(
        "/sales", json={"lines": [payload(line_no=2), payload(line_no=3)]}, headers=HEADERS
    )

    assert response.json() == {"accepted": 1, "duplicates": 1}
    assert len(data_file.read_text(encoding="utf-8").splitlines()) == 3


def test_再起動しても記録済みの明細を覚えている(data_file: Path) -> None:
    TestClient(create_app(KEY, data_file)).post("/sales", json={"lines": [payload()]}, headers=HEADERS)

    again = TestClient(create_app(KEY, data_file)).post(
        "/sales", json={"lines": [payload()]}, headers=HEADERS
    )

    assert again.json() == {"accepted": 0, "duplicates": 1}


@pytest.mark.parametrize(
    "change",
    [
        {"sales_date": "2027/05/10"},
        {"quantity": "abc"},
        {"tax_rate": "10"},
        {"customer_code": ""},
        {"line_no": 0},
    ],
)
def test_正しくない内容は422で断る(client: TestClient, change: dict[str, object]) -> None:
    response = client.post("/sales", json={"lines": [payload() | change]}, headers=HEADERS)

    assert response.status_code == 422


def test_空の送信は断る(client: TestClient) -> None:
    assert client.post("/sales", json={"lines": []}, headers=HEADERS).status_code == 422


def test_死活確認はAPIキーなしで通る(client: TestClient) -> None:
    assert client.get("/health").json() == {"status": "ok"}


def test_元伝票番号つきの送信を記録し_ない送信も受け取る(client: TestClient, data_file: Path) -> None:
    with_original = payload(slip="SL2")
    with_original["original_slip_number"] = "SL1"

    response = client.post("/sales", json={"lines": [with_original, payload(slip="SL3")]}, headers=HEADERS)

    assert response.json() == {"accepted": 2, "duplicates": 0}
    saved = [json.loads(x) for x in data_file.read_text(encoding="utf-8").splitlines()]
    assert [x["original_slip_number"] for x in saved] == ["SL1", ""]


def test_基準の項目のない古い送信も受け取る(client: TestClient) -> None:
    line = payload()
    del line["is_tax_inclusive"], line["basis_amount"]

    response = client.post("/sales", json={"lines": [line]}, headers=HEADERS)

    assert response.json() == {"accepted": 1, "duplicates": 0}
