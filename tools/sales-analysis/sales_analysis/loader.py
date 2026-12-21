"""基幹システムが出力した売上明細 CSV を読み込んで、検証する。

CSV の列の見出しは、基幹側（SalesDetailCsvService.Header）と連携ツール（sales_sender/reader.py）と同じにしてある。
どれかを変えるときは、3か所とも直す。
"""

import csv
import io
from collections.abc import Callable, Iterable
from datetime import date
from decimal import Decimal, InvalidOperation
from pathlib import Path

import pandas as pd

#: 列の見出し（この順番で並んでいること）。
EXPECTED_HEADER: list[str] = [
    "伝票番号", "行番号", "売上日", "得意先コード", "得意先名", "商品コード", "商品名",
    "数量", "単位", "単価", "金額（税抜）", "税区分", "税率", "消費税調整額", "赤伝",
]  # fmt: skip

#: 読み込んだ表の列の名前（この順番）。
COLUMNS: list[str] = [
    "slip_number", "line_no", "sales_date", "customer_code", "customer_name", "product_code", "product_name",
    "quantity", "unit", "unit_price", "amount", "tax_category", "tax_rate", "tax_adjustment", "is_reversal",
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


def load_files(paths: Iterable[Path]) -> pd.DataFrame:
    """CSV ファイルを1つ以上読んで、売上明細の表（1行が明細1件）にする。

    金額（円）は整数、数量・単価・税率は Decimal で持つ（小数の誤差を出さない）。
    同じ（伝票番号, 行番号）が複数のファイルにまたがって重なると、同じ CSV を2回渡したと考えて誤りにする。

    Raises:
        CsvFormatError: 見出しや値に誤りがあるとき（誤りはすべて集めてから投げる）。
        OSError: ファイルを開けないとき。
    """
    records: list[dict[str, object]] = []
    errors: list[str] = []
    seen: dict[tuple[str, int], str] = {}
    for path in paths:
        try:
            rows = _parse_rows(decode(path.read_bytes()))
        except CsvFormatError as ex:
            errors.extend(f"{path.name}: {error}" for error in ex.errors)
            continue
        for number, record in rows:
            key = (str(record["slip_number"]), int(str(record["line_no"])))
            if key in seen:
                errors.append(
                    f"{path.name} {number}行目: 伝票番号 {key[0]} の {key[1]} 行目が重複しています"
                    f"（{seen[key]} にもあります）。"
                )
                continue
            seen[key] = path.name
            records.append(record)
    if errors:
        raise CsvFormatError(errors)

    frame = pd.DataFrame.from_records(records, columns=COLUMNS)
    frame["sales_date"] = pd.to_datetime(frame["sales_date"])
    frame["amount"] = frame["amount"].astype("int64")
    frame["line_no"] = frame["line_no"].astype("int64")
    return frame


def _parse_rows(text: str) -> list[tuple[int, dict[str, object]]]:
    """CSV の文字列を、（行番号, 1行分の値）の一覧にする。ファイルの中の重複も、ここで見つける。"""
    rows = list(csv.reader(io.StringIO(text, newline="")))
    if not rows or rows[0] != EXPECTED_HEADER:
        raise CsvFormatError(["1行目: 列の見出しが想定と違います（基幹の売上明細 CSV か確認してください）。"])

    parsed: list[tuple[int, dict[str, object]]] = []
    errors: list[str] = []
    seen: set[tuple[str, int]] = set()
    # 1行目は見出しなので、データは2行目から。
    for number, row in enumerate(rows[1:], start=2):
        if not row:
            continue
        try:
            record = _parse_row(row)
        except ValueError as ex:
            errors.append(f"{number}行目: {ex}")
            continue
        key = (str(record["slip_number"]), int(str(record["line_no"])))
        if key in seen:
            errors.append(f"{number}行目: 伝票番号 {key[0]} の {key[1]} 行目が重複しています。")
            continue
        seen.add(key)
        parsed.append((number, record))

    if errors:
        raise CsvFormatError(errors)
    return parsed


def _parse_row(row: list[str]) -> dict[str, object]:
    """1行を値の辞書にする。誤りがあれば、列の名前つきの ValueError を投げる。"""
    if len(row) != len(EXPECTED_HEADER):
        raise ValueError(f"列の数が {len(row)} 個です（{len(EXPECTED_HEADER)} 個のはずです）。")
    cell = dict(zip(EXPECTED_HEADER, row, strict=True))

    return {
        "slip_number": _required_text(cell, "伝票番号"),
        "line_no": _convert(cell, "行番号", int),
        "sales_date": _convert(cell, "売上日", date.fromisoformat),
        "customer_code": _required_text(cell, "得意先コード"),
        "customer_name": _required_text(cell, "得意先名"),
        # 商品を選ばない行（調整など）は、商品コードが空になる。
        "product_code": _text(cell["商品コード"]),
        "product_name": _text(cell["商品名"]),
        "quantity": _convert(cell, "数量", _decimal),
        "unit": _text(cell["単位"]),
        "unit_price": _convert(cell, "単価", _decimal),
        "amount": _convert(cell, "金額（税抜）", _yen),
        "tax_category": _required_text(cell, "税区分"),
        "tax_rate": _convert(cell, "税率", _decimal),
        "tax_adjustment": _convert(cell, "消費税調整額", _decimal),
        "is_reversal": _flag(cell, "赤伝"),
    }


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


def _decimal(value: str) -> Decimal:
    """文字を Decimal にする。NaN や Infinity のような有限でない値は誤りにする。"""
    number = Decimal(value)
    if not number.is_finite():
        raise ValueError(value)
    return number


def _yen(value: str) -> int:
    """金額（円）を整数にする。円未満の端数がある値は誤りにする。"""
    number = _decimal(value)
    if number != number.to_integral_value():
        raise ValueError(value)
    return int(number)
