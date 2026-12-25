"""テストで使う、売上明細 CSV の作り方。"""

from collections.abc import Sequence
from pathlib import Path

import pandas as pd
import pytest

from sales_analysis.loader import EXPECTED_HEADER, load_files

HEADER = ",".join(EXPECTED_HEADER)

#: 1行分の指定（伝票番号, 行番号, 売上日, 得意先コード, 商品コード, 数量, 単位, 金額, 赤伝）。
#: 末尾に元伝票番号を足してもよい（なければ空）。
Row = (
    tuple[str, int, str, str, str, str, str, int, int]
    | tuple[str, int, str, str, str, str, str, int, int, str]
)


def csv_text(rows: Sequence[Row]) -> str:
    """指定から、基幹の売上明細 CSV の文字列を作る（名称は「会社＋コード」「商品＋コード」にする）。"""
    lines = [HEADER]
    for slip, line_no, day, customer, product, quantity, unit, amount, reversal, *rest in rows:
        original = rest[0] if rest else ""
        product_name = f"商品{product}" if product else ""
        lines.append(
            f"{slip},{line_no},{day},{customer},会社{customer},{product},{product_name},{quantity},{unit},"
            f"100,{amount},Standard,0.1,0,{reversal},税抜,{amount},{original}"
        )
    return "\r\n".join(lines) + "\r\n"


def write_csv(path: Path, rows: Sequence[Row]) -> Path:
    """CSV ファイルを書く（基幹の出力と同じ BOM 付き UTF-8）。"""
    path.write_text(csv_text(rows), encoding="utf-8-sig", newline="")
    return path


@pytest.fixture
def make_sales(tmp_path: Path):
    """指定から売上明細の表を作る関数を返す。"""

    def make(rows: Sequence[Row]) -> pd.DataFrame:
        return load_files([write_csv(tmp_path / "sales.csv", rows)])

    return make
