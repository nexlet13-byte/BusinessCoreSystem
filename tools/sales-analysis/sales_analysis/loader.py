"""基幹システムが出力した売上明細 CSV を読み込んで、検証する。

CSV の列の見出しは、基幹側（SalesDetailCsvService.Header）と連携ツール（sales_sender/reader.py）と同じにしてある。
どれかを変えるときは、3か所とも直す。
"""

import csv
import io
import re
from collections.abc import Callable, Iterable
from datetime import date
from decimal import Decimal, InvalidOperation
from pathlib import Path

import pandas as pd

#: 列の見出し（この順番で並んでいること）。
EXPECTED_HEADER: list[str] = [
    "伝票番号", "行番号", "売上日", "得意先コード", "得意先名", "商品コード", "商品名",
    "数量", "単位", "単価", "金額（税抜）", "税区分", "税率", "消費税調整額", "赤伝", "単価の基準", "基準の金額", "元伝票番号",
]  # fmt: skip

#: 読み込んだ表の列の名前（この順番）。
COLUMNS: list[str] = [
    "slip_number", "line_no", "sales_date", "customer_code", "customer_name", "product_code", "product_name",
    "quantity", "unit", "unit_price", "amount", "tax_category", "tax_rate", "tax_adjustment", "is_reversal",
    "is_tax_inclusive", "basis_amount", "original_slip_number",
]  # fmt: skip

#: 金額（円）の絶対値の上限（1兆円）。これを超える値は、打ち間違いか桁ずれとして断る。
_MAX_YEN = 10**12

#: 基幹が出す日付（yyyy-MM-dd）と数値（区切りなし、指数表記なし）の形。
_DATE_PATTERN = re.compile(r"\d{4}-\d{2}-\d{2}")
_NUMBER_PATTERN = re.compile(r"-?\d+(\.\d+)?")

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

    Raises:
        CsvFormatError: どちらの文字コードでも読めないとき（UTF-16 で保存したファイルやバイナリなど）。
    """
    try:
        return content.decode("utf-8-sig")
    except UnicodeDecodeError:
        pass
    try:
        return content.decode("cp932")
    except UnicodeDecodeError as ex:
        raise CsvFormatError(
            ["文字コードを判別できません（UTF-8 か Shift_JIS の CSV で保存してください）。"]
        ) from ex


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
    try:
        rows = list(csv.reader(io.StringIO(text, newline="")))
    except csv.Error as ex:
        raise CsvFormatError([f"CSV として読めません：{ex}"]) from ex
    if not rows or rows[0] != EXPECTED_HEADER:
        raise CsvFormatError(["1行目: 列の見出しが想定と違います（基幹の売上明細 CSV か確認してください）。"])

    parsed: list[tuple[int, dict[str, object]]] = []
    errors: list[str] = []
    seen: set[tuple[str, int]] = set()
    # 1行目は見出しなので、データは2行目から。
    for number, row in enumerate(rows[1:], start=2):
        # 空行と、全部の列が空の行（Excel で保存し直すと足されることがある）は飛ばす。
        if not any(cell.strip() for cell in row):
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
        "line_no": _convert(cell, "行番号", _line_no),
        "sales_date": _convert(cell, "売上日", _date),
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
        "is_tax_inclusive": _basis(cell, "単価の基準"),
        "basis_amount": _convert(cell, "基準の金額", _yen),
        "original_slip_number": _text(cell["元伝票番号"]),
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


def _line_no(value: str) -> int:
    """行番号（1 以上の整数）を読む。"""
    if not re.fullmatch(r"\d+", value) or int(value) < 1:
        raise ValueError(value)
    return int(value)


def _date(value: str) -> date:
    """yyyy-MM-dd の日付を読む（20270105 や週番号の形は誤りにする）。"""
    if not _DATE_PATTERN.fullmatch(value):
        raise ValueError(value)
    return date.fromisoformat(value)


def _basis(cell: dict[str, str], name: str) -> bool:
    """「税込」「税抜」の列を、税込か（真偽値）にする。"""
    if cell[name] not in ("税込", "税抜"):
        raise ValueError(f"「{name}」は「税込」か「税抜」にしてください（値「{cell[name]}」）。")
    return cell[name] == "税込"


def _decimal(value: str) -> Decimal:
    """文字を Decimal にする。基幹が出す形（符号と数字と小数点だけ）以外は、指数表記や空白つきも含めて誤りにする。"""
    if not _NUMBER_PATTERN.fullmatch(value):
        raise ValueError(value)
    return Decimal(value)


def _yen(value: str) -> int:
    """金額（円）を整数にする。円未満の端数がある値と、上限（1兆円）を超える値は誤りにする。"""
    number = _decimal(value)
    if number != number.to_integral_value() or abs(number) > _MAX_YEN:
        raise ValueError(value)
    return int(number)
