"""CSV の読み込みと検証のテスト。"""

from datetime import datetime
from decimal import Decimal
from pathlib import Path

import pytest

from sales_analysis.loader import COLUMNS, CsvFormatError, decode, load_files
from tests.conftest import HEADER, write_csv

DATA = Path(__file__).parent / "data" / "sales_small.csv"
GOOD = "SL1,1,2027-05-10,C1,会社,P1,商品,1,個,100,100,Standard,0.1,0,0,税抜,100,"


def write_text(path: Path, *rows: str, encoding: str = "utf-8-sig") -> Path:
    path.write_text("\r\n".join([HEADER, *rows]) + "\r\n", encoding=encoding, newline="")
    return path


def test_基幹の出力を読める() -> None:
    sales = load_files([DATA])

    assert list(sales.columns) == COLUMNS
    assert len(sales) == 8
    first = sales.iloc[0]
    assert first["sales_date"] == datetime(2027, 1, 10)
    assert first["amount"] == 50000
    assert first["quantity"] == Decimal(100)
    assert first["tax_rate"] == Decimal("0.1")
    assert sales["amount"].dtype == "int64"


def test_赤伝はマイナスで読める() -> None:
    sales = load_files([DATA])

    reversal = sales[sales["is_reversal"]]
    assert reversal["amount"].tolist() == [-10000]


def test_商品を選ばない行は商品コードが空になる() -> None:
    sales = load_files([DATA])

    assert sales[sales["product_code"] == ""]["product_name"].tolist() == ["送料"]


def test_複数のファイルをまとめて読める(tmp_path: Path) -> None:
    first = write_text(tmp_path / "a.csv", GOOD)
    second = write_text(tmp_path / "b.csv", GOOD.replace("SL1,1", "SL2,1"))

    assert len(load_files([first, second])) == 2


def test_同じCSVを2回渡すと重複として断る(tmp_path: Path) -> None:
    path = write_text(tmp_path / "a.csv", GOOD)

    with pytest.raises(CsvFormatError) as error:
        load_files([path, path])

    assert "重複" in error.value.errors[0]


def test_ファイルの中の重複も行番号つきで断る(tmp_path: Path) -> None:
    path = write_text(tmp_path / "a.csv", GOOD, GOOD)

    with pytest.raises(CsvFormatError) as error:
        load_files([path])

    assert error.value.errors == ["a.csv: 3行目: 伝票番号 SL1 の 1 行目が重複しています。"]


def test_見出しが違うと読めない(tmp_path: Path) -> None:
    path = tmp_path / "bad.csv"
    path.write_text("a,b\r\n1,2\r\n", encoding="utf-8")

    with pytest.raises(CsvFormatError) as error:
        load_files([path])

    assert "見出し" in error.value.errors[0]


@pytest.mark.parametrize(
    ("row", "message"),
    [
        (GOOD.replace("2027-05-10", "2027/05/10"), "「売上日」"),
        (GOOD.replace(",1,個,100,100,", ",abc,個,100,100,"), "「数量」"),
        (GOOD.replace(",個,100,100,", ",個,100,100.5,"), "「金額（税抜）」"),
        (GOOD.replace(",0.1,0,0", ",0.1,0,2"), "「赤伝」"),
        (GOOD.replace("SL1,1,", ",1,"), "「伝票番号」が空"),
        ("SL1,1,2027-05-10", "列の数"),
    ],
)
def test_値の誤りは行番号と列の名前つきで報告する(tmp_path: Path, row: str, message: str) -> None:
    path = write_text(tmp_path / "a.csv", row)

    with pytest.raises(CsvFormatError) as error:
        load_files([path])

    assert error.value.errors[0].startswith("a.csv: 2行目: ")
    assert message in error.value.errors[0]


def test_誤りは全部まとめて報告する(tmp_path: Path) -> None:
    path = write_text(
        tmp_path / "a.csv",
        GOOD.replace("2027-05-10", "x"),
        GOOD.replace("SL1,1", "SL2,1").replace(",100,100,", ",y,100,"),
    )

    with pytest.raises(CsvFormatError) as error:
        load_files([path])

    assert len(error.value.errors) == 2


def test_ExcelでShiftJISに保存し直したCSVも読める(tmp_path: Path) -> None:
    path = write_text(tmp_path / "sjis.csv", GOOD, encoding="cp932")

    assert load_files([path])["customer_name"].tolist() == ["会社"]
    assert decode("日本語".encode("cp932")) == "日本語"


def test_数式の始まりの文字の前に付けた引用符は外す(tmp_path: Path) -> None:
    path = write_text(tmp_path / "a.csv", GOOD.replace("会社", "'=会社"))

    assert load_files([path])["customer_name"].tolist() == ["=会社"]


def test_書き出したCSVを読み直せる(tmp_path: Path) -> None:
    path = write_csv(tmp_path / "a.csv", [("SL1", 1, "2027-01-01", "C1", "P1", "2.5", "個", 250, 0)])

    sales = load_files([path])

    assert sales.iloc[0]["quantity"] == Decimal("2.5")


def test_文字コードを判別できないファイルは誤りとして報告する(tmp_path: Path) -> None:
    path = tmp_path / "utf16.csv"
    path.write_bytes((HEADER + "\r\n" + GOOD + "\r\n").encode("utf-16"))

    with pytest.raises(CsvFormatError) as error:
        load_files([path])

    assert "文字コード" in error.value.errors[0]


@pytest.mark.parametrize(
    "row",
    [
        GOOD.replace("2027-05-10", "20270510"),
        GOOD.replace("2027-05-10", "2027-W19-1"),
        GOOD.replace(",1,個,100,100,", ",1e3,個,100,100,"),
        GOOD.replace(",1,個,100,100,", ", 1,個,100,100,"),
        GOOD.replace(",1,個,100,100,", ",1_000,個,100,100,"),
        GOOD.replace("SL1,1,", "SL1,0,"),
        GOOD.replace("SL1,1,", "SL1,-1,"),
        GOOD.replace(",個,100,100,", ",個,100,1" + "0" * 13 + ","),
    ],
    ids=[
        "日付8桁",
        "週番号",
        "指数表記",
        "前に空白",
        "アンダースコア",
        "行番号0",
        "行番号マイナス",
        "金額が大きすぎる",
    ],
)
def test_基幹が出さない形の値は断る(tmp_path: Path, row: str) -> None:
    path = write_text(tmp_path / "a.csv", row)

    with pytest.raises(CsvFormatError):
        load_files([path])


def test_全部の列が空の行は飛ばす(tmp_path: Path) -> None:
    path = write_text(tmp_path / "a.csv", GOOD, "," * 14)

    assert len(load_files([path])) == 1


def test_単価が税込の行は_基準と基準の金額も読む(tmp_path: Path) -> None:
    inclusive = GOOD.replace(",100,100,Standard", ",116,106,Standard").replace(",税抜,100,", ",税込,116,")
    path = write_text(tmp_path / "a.csv", inclusive)

    sales = load_files([path])

    assert sales["is_tax_inclusive"].tolist() == [True]
    assert sales["amount"].tolist() == [106]
    assert sales["basis_amount"].tolist() == [116]


def test_元伝票番号を読む(tmp_path: Path) -> None:
    red = GOOD.replace("SL1", "SL2").replace(",0,税抜,100,", ",1,税抜,100,SL1")
    path = write_text(tmp_path / "a.csv", GOOD, red)

    sales = load_files([path])

    assert sales["original_slip_number"].tolist() == ["", "SL1"]


def test_単価の基準が税込でも税抜でもないと誤りにする(tmp_path: Path) -> None:
    path = write_text(tmp_path / "a.csv", GOOD.replace(",税抜,", ",不明,"))

    with pytest.raises(CsvFormatError) as error:
        load_files([path])

    assert "「単価の基準」" in error.value.errors[0]
