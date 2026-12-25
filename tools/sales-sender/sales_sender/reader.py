"""基幹システムが出力した売上明細 CSV を読み込んで、検証する。

CSV の列の見出しは、基幹側（SalesDetailCsvService.Header）と同じにしてある。
どちらかを変えるときは、両方を直す。
"""

import csv
import io
from collections.abc import Callable
from datetime import date
from decimal import Decimal, InvalidOperation
from pathlib import Path

from sales_sender.models import SalesLine

#: 列の見出し（この順番で並んでいること）。
EXPECTED_HEADER: list[str] = [
    "伝票番号", "行番号", "売上日", "得意先コード", "得意先名", "商品コード", "商品名",
    "数量", "単位", "単価", "金額（税抜）", "税区分", "税率", "消費税調整額", "赤伝", "単価の基準", "基準の金額", "元伝票番号",
]  # fmt: skip

#: Excel が式として実行しないよう、基幹が文字の先頭に付ける ' の対象になる文字。
_FORMULA_STARTS = "=+-@\t\r"


class CsvFormatError(Exception):
    """CSV の形式や内容に誤りがあるときの例外。誤りは行ごとにまとめて持つ。"""

    def __init__(self, errors: list[str]) -> None:
        super().__init__(f"CSV に誤りが {len(errors)} 件あります。")
        self.errors = errors


def decode(content: bytes) -> str:
    """バイト列を文字列にする。

    基幹の出力は BOM 付き UTF-8。Excel で保存し直すと Shift_JIS（cp932）になるので、
    UTF-8 として読めなければ cp932 として読む。
    """
    try:
        return content.decode("utf-8-sig")
    except UnicodeDecodeError:
        return content.decode("cp932")


def read_file(path: Path) -> list[SalesLine]:
    """CSV ファイルを読んで、売上明細の一覧にする。

    Raises:
        CsvFormatError: 見出しや値に誤りがあるとき（誤りはすべて集めてから投げる）。
        OSError: ファイルを開けないとき。
    """
    return parse(decode(path.read_bytes()))


def parse(text: str) -> list[SalesLine]:
    """CSV の文字列を、売上明細の一覧にする。"""
    rows = list(csv.reader(io.StringIO(text, newline="")))
    if not rows or rows[0] != EXPECTED_HEADER:
        raise CsvFormatError(["1行目: 列の見出しが想定と違います（基幹の売上明細 CSV か確認してください）。"])

    lines: list[SalesLine] = []
    errors: list[str] = []
    seen: set[tuple[str, int]] = set()
    # 1行目は見出しなので、データは2行目から。
    for number, row in enumerate(rows[1:], start=2):
        if not row:
            continue
        try:
            line = _parse_row(row)
        except ValueError as ex:
            errors.append(f"{number}行目: {ex}")
            continue
        if line.key in seen:
            errors.append(
                f"{number}行目: 伝票番号 {line.slip_number} の {line.line_no} 行目が重複しています。"
            )
        seen.add(line.key)
        lines.append(line)

    if errors:
        raise CsvFormatError(errors)
    return lines


def _parse_row(row: list[str]) -> SalesLine:
    """1行を売上明細にする。誤りがあれば、列の名前つきの ValueError を投げる。"""
    if len(row) != len(EXPECTED_HEADER):
        raise ValueError(f"列の数が {len(row)} 個です（{len(EXPECTED_HEADER)} 個のはずです）。")
    cell = dict(zip(EXPECTED_HEADER, row, strict=True))

    return SalesLine(
        slip_number=_required_text(cell, "伝票番号"),
        line_no=_convert(cell, "行番号", int),
        sales_date=_convert(cell, "売上日", date.fromisoformat),
        customer_code=_required_text(cell, "得意先コード"),
        customer_name=_required_text(cell, "得意先名"),
        # 商品を選ばない行（調整など）は、商品コードが空になる。
        product_code=_text(cell["商品コード"]),
        product_name=_text(cell["商品名"]),
        quantity=_convert(cell, "数量", _decimal),
        unit=_text(cell["単位"]),
        unit_price=_convert(cell, "単価", _decimal),
        amount=_convert(cell, "金額（税抜）", _decimal),
        tax_category=_required_text(cell, "税区分"),
        tax_rate=_convert(cell, "税率", _decimal),
        tax_adjustment=_convert(cell, "消費税調整額", _decimal),
        is_reversal=_flag(cell, "赤伝"),
        is_tax_inclusive=_basis(cell, "単価の基準"),
        basis_amount=_convert(cell, "基準の金額", _decimal),
        original_slip_number=_text(cell["元伝票番号"]),
    )


def _text(value: str) -> str:
    """文字の列を取り出す。基幹が数式の始まりの文字の前に付けた ' を外す。"""
    if len(value) > 1 and value[0] == "'" and value[1] in _FORMULA_STARTS:
        return value[1:]
    return value


def _required_text(cell: dict[str, str], name: str) -> str:
    """空でない文字の列を取り出す。"""
    value = _text(cell[name])
    if not value:
        raise ValueError(f"「{name}」が空です。")
    return value


def _convert[T](cell: dict[str, str], name: str, convert: Callable[[str], T]) -> T:
    """列の値を数値や日付に変える。変えられなければ、列の名前つきのエラーにする。"""
    try:
        return convert(cell[name])
    except (ValueError, InvalidOperation) as ex:
        raise ValueError(f"「{name}」の値「{cell[name]}」を読めません。") from ex


def _flag(cell: dict[str, str], name: str) -> bool:
    """0 / 1 の列を真偽値にする。"""
    if cell[name] not in ("0", "1"):
        raise ValueError(f"「{name}」は 0 か 1 にしてください（値「{cell[name]}」）。")
    return cell[name] == "1"


def _basis(cell: dict[str, str], name: str) -> bool:
    """「税込」「税抜」の列を、税込か（真偽値）にする。"""
    if cell[name] not in ("税込", "税抜"):
        raise ValueError(f"「{name}」は「税込」か「税抜」にしてください（値「{cell[name]}」）。")
    return cell[name] == "税込"


def _decimal(value: str) -> Decimal:
    """文字を Decimal にする。NaN や Infinity のような有限でない値は誤りにする。"""
    number = Decimal(value)
    if not number.is_finite():
        raise ValueError(value)
    return number
