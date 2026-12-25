"""レポート（HTML）と集計 CSV の出力のテスト。"""

from dataclasses import replace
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
    assert "赤伝と取り消された伝票は除く" in html  # マイナスの金額の見出し（サンプルのマイナスは赤伝だけ）
    assert "うち赤伝（訂正・取消）の行：件数 / 金額" in html and "1 / -10,000円" in html
    assert "2027-04" in html and "41,933円" in html  # 予測
    assert "サンプル商事" in html and "180個" in html
    assert "data:image/png;base64," in html


def test_HTMLの文字は無害化される(analysis) -> None:
    abc_customers = analysis.abc_customers.copy()
    abc_customers.loc[1, "name"] = "<script>alert(1)</script>"

    html = build_html(replace(analysis, abc_customers=abc_customers))  # 共有のデータは書き換えない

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


def test_集計CSVの文字は数式として実行されないよう引用符を付ける(make_sales, tmp_path: Path) -> None:
    sales = make_sales([("S1", 1, "2027-01-05", "C1", "P1", "1", "個", 100, 0)])
    sales["customer_name"] = "=HYPERLINK(1)"
    sales["product_name"] = "+cmd"

    write_outputs(analyze(sales), tmp_path)

    customers = (tmp_path / CUSTOMERS_FILE).read_text(encoding="utf-8-sig")
    products = (tmp_path / PRODUCTS_FILE).read_text(encoding="utf-8-sig")
    assert "'=HYPERLINK(1)" in customers
    assert "'+cmd" in products


def test_コードにドル記号が2つあってもグラフが描ける(make_sales) -> None:
    sales = make_sales([("S1", 1, "2027-01-05", "C$1$", "P1", "1", "個", 100, 0)])

    assert pareto_chart(analyze(sales).abc_customers, "題").get_axes()


def test_月の途中までのデータには注意書きを出す(make_sales) -> None:
    sales = make_sales([("S1", 1, "2027-01-10", "C1", "P1", "1", "個", 100, 0)])

    html = build_html(analyze(sales))

    assert "月末ではありません" in html and "2027-01" in html


def test_概要に赤伝の件数と金額が出る(analysis) -> None:
    html = build_html(analysis)

    assert "赤伝（訂正・取消）の行" in html and "1 / -10,000円" in html


def test_書く前に失敗したら何も書かない(analysis, tmp_path: Path, monkeypatch: pytest.MonkeyPatch) -> None:
    def broken(_analysis) -> str:
        raise ValueError("失敗")

    monkeypatch.setattr("sales_analysis.report.build_html", broken)

    with pytest.raises(ValueError, match="失敗"):
        write_outputs(analysis, tmp_path / "out")

    assert not (tmp_path / "out").exists()


def test_日本語のフォントがないと警告を出す(
    analysis, monkeypatch: pytest.MonkeyPatch, caplog: pytest.LogCaptureFixture
) -> None:
    monkeypatch.setattr("sales_analysis.report.find_japanese_font", lambda: None)

    with caplog.at_level("WARNING", logger="sales_analysis"):
        build_html(analysis)

    assert "フォント" in caplog.text
