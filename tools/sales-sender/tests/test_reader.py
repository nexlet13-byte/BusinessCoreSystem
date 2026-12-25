"""CSV の読み込みと検証のテスト。"""

from datetime import date
from decimal import Decimal
from pathlib import Path

import pytest

from sales_sender.reader import EXPECTED_HEADER, CsvFormatError, decode, parse, read_file

DATA = Path(__file__).parent / "data" / "sales_detail.csv"
HEADER = ",".join(EXPECTED_HEADER)


def csv_of(*rows: str) -> str:
    """見出しつきの CSV の文字列を作る。"""
    return "\r\n".join([HEADER, *rows]) + "\r\n"


GOOD_ROW = "SL1,1,2027-05-10,C1,会社,P1,商品,1,個,100,100,Standard,0.1,0,0,税抜,100,"


def test_基幹の出力を読める() -> None:
    lines = read_file(DATA)

    assert [(x.slip_number, x.line_no) for x in lines] == [
        ("SL000001", 1),
        ("SL000001", 2),
        ("SL000002", 1),
        ("SL000003", 1),
    ]
    first = lines[0]
    assert first.sales_date == date(2027, 5, 10)
    assert first.quantity == Decimal(3)
    assert first.amount == Decimal(1500)
    assert first.tax_rate == Decimal("0.1")
    assert first.is_reversal is False


def test_赤伝はマイナスで読み_元と合計すると0になる() -> None:
    lines = [
        x for x in read_file(DATA) if x.slip_number in ("SL000001", "SL000002") and x.product_code == "P-1001"
    ]

    assert [x.is_reversal for x in lines] == [False, True]
    assert sum(x.amount for x in lines) == 0


def test_小数の金額も誤差なく読む() -> None:
    assert read_file(DATA)[1].unit_price == Decimal("1200.5")


def test_商品がない行と引用符つきの値を読める() -> None:
    adjustment = read_file(DATA)[3]

    assert adjustment.customer_name == "北海道,商会"
    assert adjustment.product_code == ""
    assert adjustment.tax_adjustment == Decimal(-10)
    # 基幹が式の始まりの文字の前に付けた ' は外す。
    assert adjustment.product_name == "=消費税の調整"


def test_ShiftJISで保存し直したCSVも読める() -> None:
    text = csv_of(GOOD_ROW)

    assert decode(text.encode("cp932")) == text
    assert parse(decode(text.encode("cp932")))[0].customer_name == "会社"


def test_見出しが違うと読めない() -> None:
    with pytest.raises(CsvFormatError) as error:
        parse("a,b,c\r\n1,2,3\r\n")

    assert "1行目" in error.value.errors[0]


def test_誤りは行番号つきですべて集める() -> None:
    bad_date = GOOD_ROW.replace("2027-05-10", "2027/05/10")
    bad_flag = GOOD_ROW.replace(",0,0", ",0,2").replace("SL1", "SL2")
    short = "SL3,1,2027-05-10"

    with pytest.raises(CsvFormatError) as error:
        parse(csv_of(GOOD_ROW, bad_date, bad_flag, short))

    messages = error.value.errors
    assert len(messages) == 3
    assert messages[0].startswith("3行目") and "売上日" in messages[0]
    assert messages[1].startswith("4行目") and "赤伝" in messages[1]
    assert messages[2].startswith("5行目") and "列の数" in messages[2]


@pytest.mark.parametrize("amount", ["NaN", "Infinity", "abc", ""])
def test_数値にならない金額は誤りにする(amount: str) -> None:
    with pytest.raises(CsvFormatError):
        parse(csv_of(GOOD_ROW.replace(",100,100,", f",100,{amount},")))


def test_同じ伝票と行番号の重複は誤りにする() -> None:
    with pytest.raises(CsvFormatError) as error:
        parse(csv_of(GOOD_ROW, GOOD_ROW))

    assert "重複" in error.value.errors[0]


def test_必須の列が空だと誤りにする() -> None:
    with pytest.raises(CsvFormatError) as error:
        parse(csv_of(GOOD_ROW.replace("C1,会社", ",会社")))

    assert "得意先コード" in error.value.errors[0]


def test_単価が税込の行は_基準と基準の金額を読む() -> None:
    inclusive = GOOD_ROW.replace(",100,100,Standard", ",116,106,Standard").replace(",税抜,100,", ",税込,116,")

    line = parse(csv_of(GOOD_ROW, inclusive.replace("SL1", "SL2")))

    assert [x.is_tax_inclusive for x in line] == [False, True]
    assert line[1].amount == Decimal(106)
    assert line[1].basis_amount == Decimal(116)
    assert line[1].to_payload()["is_tax_inclusive"] is True
    assert line[1].to_payload()["basis_amount"] == "116"


def test_元伝票番号を読み_送る内容にも入れる() -> None:
    red = (
        GOOD_ROW.replace("SL1", "SL2")
        .replace(",0,税抜,100,", ",1,税抜,100,SL1")
        .replace(",100,100,", ",-100,-100,")
    )

    line = parse(csv_of(GOOD_ROW, red))

    assert [x.original_slip_number for x in line] == ["", "SL1"]
    assert line[1].to_payload()["original_slip_number"] == "SL1"


def test_単価の基準は税込か税抜だけ() -> None:
    with pytest.raises(CsvFormatError) as error:
        parse(csv_of(GOOD_ROW.replace(",税抜,", ",不明,")))

    assert "「単価の基準」" in error.value.errors[0]


def test_古い見出しのCSVは読めない() -> None:
    old_header = ",".join(EXPECTED_HEADER[:-2])

    with pytest.raises(CsvFormatError) as error:
        parse(f"{old_header}\r\nSL1,1,2027-05-10,C1,会社,P1,商品,1,個,100,100,Standard,0.1,0,0\r\n")

    assert "見出し" in error.value.errors[0]
