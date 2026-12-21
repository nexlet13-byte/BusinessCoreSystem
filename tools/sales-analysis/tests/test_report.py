"""レポート（HTML）と集計 CSV の出力のテスト。"""

from pathlib import Path

import pandas as pd
import pytest

from sales_analysis.analysis import analyze
from sales_analysis.loader import load_files
from sales_analysis.report import (
    CUSTOMERS_FILE,
    MONTHLY_FILE,
    PRODUCTS_FILE,
    REPORT_FILE,
    build_html,
    monthly_chart,
    pareto_chart,
    write_outputs,
)

DATA = Path(__file__).parent / "data" / "sales_small.csv"


@pytest.fixture(scope="module")
def analysis():
    return analyze(load_files([DATA]))


def test_HTMLに主要な数値が入る(analysis) -> None:
    html = build_html(analysis)

    assert "125,800円" in html  # 売上金額
    assert "-10,000円（7.4%）" in html  # マイナスの金額と率
    assert "2027-04" in html and "41,933円" in html  # 予測
    assert "サンプル商事" in html and "180個" in html
    assert "data:image/png;base64," in html


def test_HTMLの文字は無害化される(analysis) -> None:
    analysis.abc_customers.loc[1, "name"] = "<script>alert(1)</script>"

    html = build_html(analysis)

    assert "<script>" not in html
    assert "&lt;script&gt;" in html


def test_出力先がなければ作って4つのファイルを書く(analysis, tmp_path: Path) -> None:
    out = tmp_path / "a" / "b"

    paths = write_outputs(analysis, out)

    assert sorted(p.name for p in paths) == sorted([REPORT_FILE, MONTHLY_FILE, CUSTOMERS_FILE, PRODUCTS_FILE])
    assert all(p.exists() for p in paths)


def test_月別のCSVは日本語の見出しで前年同月の欠損は空になる(analysis, tmp_path: Path) -> None:
    write_outputs(analysis, tmp_path)

    monthly = pd.read_csv(tmp_path / MONTHLY_FILE, encoding="utf-8-sig")

    assert monthly.columns[:4].tolist() == ["月", "売上金額", "伝票数", "明細数"]
    assert monthly["売上金額"].tolist() == [80000, 35800, 10000]
    assert monthly["前年同月比"].isna().all()


def test_ABCのCSV(analysis, tmp_path: Path) -> None:
    write_outputs(analysis, tmp_path)

    customers = pd.read_csv(tmp_path / CUSTOMERS_FILE, encoding="utf-8-sig")
    products = pd.read_csv(tmp_path / PRODUCTS_FILE, encoding="utf-8-sig")

    assert customers["ランク"].tolist() == ["A", "A", "B"]
    assert customers.columns[:3].tolist() == ["順位", "得意先コード", "得意先名"]
    assert products["数量"].tolist() == ["180個", "35ケース", "1式"]


def test_グラフが描ける(analysis) -> None:
    for figure in (monthly_chart(analysis), pareto_chart(analysis.abc_customers, "題")):
        assert figure.get_axes()
