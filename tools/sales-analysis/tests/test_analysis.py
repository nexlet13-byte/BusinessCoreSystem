"""集計（月別の推移、前年同月比、移動平均と予測、ABC 分析）のテスト。数字は手で計算できる固定のデータ。"""

from pathlib import Path

import pandas as pd
import pytest

from sales_analysis.analysis import (
    AnalysisError,
    abc_analysis,
    analyze,
    forecast_next_month,
    monthly_summary,
    summarize,
)
from sales_analysis.loader import load_files

DATA = Path(__file__).parent / "data" / "sales_small.csv"


@pytest.fixture
def small() -> pd.DataFrame:
    return load_files([DATA])


def sale(
    slip: str, day: str, customer: str, amount: int, product: str = "P1"
) -> tuple[str, int, str, str, str, str, str, int, int]:
    """1明細（数量1・個）の指定。"""
    return (slip, 1, day, customer, product, "1", "個", amount, 0)


def test_月別の金額と件数(small: pd.DataFrame) -> None:
    monthly = monthly_summary(small)

    assert [str(m) for m in monthly.index] == ["2027-01", "2027-02", "2027-03"]
    assert monthly["amount"].tolist() == [80000, 35800, 10000]
    assert monthly["slips"].tolist() == [2, 3, 0]  # 3月は通常の伝票 1 件と赤伝 1 件で、赤伝は 1 件を引く
    assert monthly["lines"].tolist() == [3, 3, 2]


def test_マイナスの金額の率は月ごとに出る(small: pd.DataFrame) -> None:
    monthly = monthly_summary(small)

    # サンプルの 3 月の -10,000 円は赤伝（元伝票番号なし）なので、返品・値引きには数えない。
    assert monthly["negative_amount"].tolist() == [0, 0, 0]
    assert monthly["negative_rate"].tolist() == [0, 0, 0]


def test_返品の率は_赤伝とその元の伝票を除いて月ごとに出る(make_sales) -> None:
    rows = [
        sale("S1", "2027-01-10", "C1", 10000),
        sale("S2", "2027-01-20", "C1", 4000),  # 次の月に赤伝で取り消した伝票（元の伝票）
        ("R1", 1, "2027-02-05", "C1", "P1", "-1", "個", -4000, 1, "S2"),  # 赤伝
        sale("S3", "2027-02-10", "C1", 6000),
        sale("RT", "2027-02-15", "C1", -1500),  # 返品
    ]
    monthly = monthly_summary(make_sales(rows))

    # 取り消した伝票（4,000）と赤伝（-4,000）は、月をまたいでいても、どちらの月の率にも入れない。
    assert monthly["gross_amount"].tolist() == [10000, 6000]
    assert monthly["negative_amount"].tolist() == [0, -1500]
    assert monthly["negative_rate"].tolist() == [0, 0.25]
    summary = summarize(make_sales(rows))
    assert (summary.gross_amount, summary.negative_amount) == (16000, -1500)
    assert summary.negative_rate == pytest.approx(1500 / 16000)
    assert (summary.reversal_lines, summary.reversal_amount) == (1, -4000)
    assert summary.net_amount == 16000 - 1500


def test_元伝票番号のない赤伝は_その行だけを率から除く(make_sales) -> None:
    rows = [
        sale("S1", "2027-01-10", "C1", 5000),
        ("R1", 1, "2027-01-12", "C1", "P1", "-1", "個", -2000, 1),
    ]

    summary = summarize(make_sales(rows))

    assert (summary.gross_amount, summary.negative_amount) == (5000, 0)


def test_3か月移動平均は3か月そろってから出る(small: pd.DataFrame) -> None:
    moving = monthly_summary(small)["moving_average"].tolist()

    assert pd.isna(moving[0]) and pd.isna(moving[1])
    assert moving[2] == pytest.approx((80000 + 35800 + 10000) / 3)


def test_売上のない月も0の行として入る(make_sales) -> None:
    sales = make_sales([sale("S1", "2027-01-05", "C1", 100), sale("S2", "2027-04-05", "C1", 400)])

    monthly = monthly_summary(sales)

    assert [str(m) for m in monthly.index] == ["2027-01", "2027-02", "2027-03", "2027-04"]
    assert monthly["amount"].tolist() == [100, 0, 0, 400]


def test_前年同月比は前年同月がある月だけ出る(make_sales) -> None:
    sales = make_sales(
        [
            sale("S1", "2026-03-05", "C1", 1000),
            sale("S2", "2027-03-05", "C1", 1500),
            sale("S3", "2027-02-05", "C1", 700),
        ]
    )

    monthly = monthly_summary(sales)

    march = monthly.loc[pd.Period("2027-03")]
    assert march["previous_year_amount"] == 1000
    assert march["year_over_year"] == pytest.approx(1.5)
    assert pd.isna(monthly.loc[pd.Period("2027-02")]["previous_year_amount"])  # 前年2月は期間の外
    assert pd.isna(monthly.loc[pd.Period("2027-02")]["year_over_year"])


@pytest.mark.parametrize("previous", [0, -500])
def test_前年同月が0以下なら前年同月比は出さない(make_sales, previous: int) -> None:
    rows = [sale("S2", "2027-03-05", "C1", 1500)]
    rows.append(sale("S1", "2026-03-05", "C1", previous if previous else 1))
    if not previous:
        rows.append(sale("S0", "2026-03-06", "C1", -1))  # 前年同月の合計をちょうど0にする
    monthly = monthly_summary(make_sales(rows))

    assert monthly.loc[pd.Period("2027-03")]["previous_year_amount"] == previous
    assert pd.isna(monthly.loc[pd.Period("2027-03")]["year_over_year"])


def test_予測は直近3か月の平均で月が足りなければ出さない(small: pd.DataFrame, make_sales) -> None:
    forecast = forecast_next_month(monthly_summary(small))

    assert forecast is not None
    assert str(forecast.month) == "2027-04"
    assert forecast.amount == pytest.approx((80000 + 35800 + 10000) / 3)
    assert forecast_next_month(monthly_summary(make_sales([sale("S1", "2027-01-05", "C1", 100)]))) is None


def test_期間全体の概要(small: pd.DataFrame) -> None:
    summary = summarize(small)

    assert (summary.net_amount, summary.gross_amount, summary.negative_amount) == (125800, 135800, 0)
    assert (summary.slips, summary.lines, summary.customers, summary.products) == (5, 8, 3, 2)
    assert summary.negative_rate == 0
    assert (summary.reversal_lines, summary.reversal_amount) == (1, -10000)
    assert (str(summary.first_month), str(summary.last_month)) == ("2027-01", "2027-03")


def test_得意先のABC分析(small: pd.DataFrame) -> None:
    table = abc_analysis(small, "customer_code", "customer_name")

    assert table["code"].tolist() == ["C0001", "C0002", "C0003"]
    assert table["amount"].tolist() == [80000, 25000, 20800]
    assert table["abc"].tolist() == ["A", "A", "B"]  # 2行目は足す前の累積 63.6% < 70% なので A
    assert table["cumulative_share"].tolist()[-1] == pytest.approx(1.0)
    assert table["name"].tolist()[0] == "サンプル商事"
    assert list(table.index) == [1, 2, 3]


def test_商品のABC分析は商品なしをまとめて数量を単位ごとに出す(small: pd.DataFrame) -> None:
    analysis = analyze(small)

    products = analysis.abc_products
    assert products["code"].tolist() == ["P-1001", "P-2001", "（商品なし）"]
    assert products["abc"].tolist() == ["A", "B", "C"]
    assert products["quantity"].tolist() == ["180個", "35ケース", "1式"]


@pytest.mark.parametrize(
    ("amounts", "expected"),
    [
        ([70, 20, 10], ["A", "B", "C"]),  # 70%ちょうどに届いた行まで A、90%ちょうどに届いた行まで B
        ([60, 20, 20], ["A", "A", "B"]),  # 2行目を足す前は 60% で、A の基準に届いていない
        ([100], ["A"]),
        ([50, 50], ["A", "A"]),
        ([40, 30, 20, 10], ["A", "A", "B", "C"]),
    ],
)
def test_ABCのランクの境界(make_sales, amounts: list[int], expected: list[str]) -> None:
    sales = make_sales([sale(f"S{i}", "2027-01-05", f"C{i}", amount) for i, amount in enumerate(amounts)])

    assert abc_analysis(sales, "customer_code", "customer_name")["abc"].tolist() == expected


def test_合計がマイナスの行は構成比を出さずCの末尾に置く(make_sales) -> None:
    sales = make_sales(
        [
            sale("S1", "2027-01-05", "C1", 1000),
            sale("S2", "2027-01-05", "C2", 500),
            sale("S3", "2027-01-05", "C3", -300),
        ]
    )

    table = abc_analysis(sales, "customer_code", "customer_name")

    assert table["code"].tolist() == ["C1", "C2", "C3"]
    assert table["abc"].tolist() == ["A", "A", "C"]  # 2行目を足す前の累積は 66.7% で、A の基準に届いていない
    assert table["share"].tolist()[:2] == pytest.approx([1000 / 1500, 500 / 1500])  # 分母はプラスの合計だけ
    assert pd.isna(table["share"].tolist()[2]) and pd.isna(table["cumulative_share"].tolist()[2])


def test_ABCの基準は小数の誤差に左右されない(make_sales) -> None:
    # 0.7 × 1,000 = 700 ちょうど（float の掛け算では 700.0000000000001 のようになりうる）。
    sales = make_sales([sale("S1", "2027-01-05", "C1", 700), sale("S2", "2027-01-05", "C2", 300)])

    assert abc_analysis(sales, "customer_code", "customer_name")["abc"].tolist() == ["A", "B"]


def test_名称が途中で変わっても1行にまとめて新しい名称を使う(make_sales) -> None:
    sales = make_sales([sale("S1", "2027-01-05", "C1", 100), sale("S2", "2027-02-05", "C1", 100)])
    sales.loc[sales["slip_number"] == "S2", "customer_name"] = "新しい会社名"

    table = abc_analysis(sales, "customer_code", "customer_name")

    assert len(table) == 1
    assert table.iloc[0]["name"] == "新しい会社名"
    assert table.iloc[0]["amount"] == 200


@pytest.mark.parametrize(("a", "b"), [(0.9, 0.7), (0, 0.9), (0.7, 1.1), (0.7, 0.7)])
def test_ABCの基準が正しくないと断る(small: pd.DataFrame, a: float, b: float) -> None:
    with pytest.raises(AnalysisError):
        analyze(small, a, b)


def test_明細がないと分析できない(small: pd.DataFrame) -> None:
    with pytest.raises(AnalysisError):
        analyze(small.iloc[0:0])


def test_1行だけでも分析できる(make_sales) -> None:
    analysis = analyze(make_sales([sale("S1", "2027-01-05", "C1", 100)]))

    assert analysis.summary.net_amount == 100
    assert analysis.forecast is None
    assert analysis.abc_customers["abc"].tolist() == ["A"]


def test_ABCの基準はfloatの誤差が出る値でも正しく比べる(make_sales) -> None:
    # float では 0.55 * 100 = 55.00000000000001 になり、1行目（55）を足したあとの累積が基準に届いていないと誤判定される。
    sales = make_sales([sale("S1", "2027-01-05", "C1", 55), sale("S2", "2027-01-05", "C2", 45)])

    table = abc_analysis(sales, "customer_code", "customer_name", 0.55, 0.9)

    assert table["abc"].tolist() == ["A", "B"]


def test_最後の月が月の途中までなら予測には使わず印を付ける(make_sales) -> None:
    sales = make_sales(
        [
            sale("S1", "2027-01-31", "C1", 100),
            sale("S2", "2027-02-28", "C1", 200),
            sale("S3", "2027-03-31", "C1", 300),
            sale("S4", "2027-04-10", "C1", 50),
        ]
    )

    result = analyze(sales)

    assert result.partial_month == pd.Period("2027-04")
    assert result.forecast is not None
    assert result.forecast.month == pd.Period("2027-04")  # 月末までそろった 1〜3 月の平均で、4月を予測する
    assert result.forecast.amount == pytest.approx(200)


def test_最後の売上日が月末なら途中の印は付かない(small) -> None:
    assert analyze(small).partial_month is None


def test_赤伝の件数と金額を別に数える(small) -> None:
    summary = summarize(small)

    assert summary.reversal_lines == 1
    assert summary.reversal_amount == -10000
    assert summary.last_date.isoformat() == "2027-03-31"


def test_数量が足して0になった単位は出さない(make_sales) -> None:
    sales = make_sales(
        [
            ("S1", 1, "2027-01-05", "C1", "P1", "10", "個", 1000, 0),
            ("S2", 1, "2027-01-06", "C1", "P1", "-10", "個", -1000, 0),
            ("S3", 1, "2027-01-07", "C1", "P2", "3", "ケース", 300, 0),
        ]
    )

    table = analyze(sales).abc_products.set_index("code")

    assert table.loc["P1", "quantity"] == ""
    assert table.loc["P2", "quantity"] == "3ケース"
