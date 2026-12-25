"""売上明細の集計（月別の推移、前年同月比、移動平均と予測、ABC 分析、マイナスの金額の率）。

どの関数も、loader.load_files が返す表を受け取って、結果を返すだけの純粋な関数（ファイルや画面には触らない）。
金額は税抜の円。赤伝・返品・値引きは金額がマイナスの行なので、そのまま足すと売上から引かれる。
"""

from collections import defaultdict
from dataclasses import dataclass
from datetime import date
from decimal import Decimal

import pandas as pd

#: 移動平均と予測に使う月の数。
MOVING_AVERAGE_MONTHS = 3

#: 商品コードのない行（調整・諸口など）の ABC 分析での表示。
NO_PRODUCT = "（商品なし）"


class AnalysisError(Exception):
    """分析の条件やデータに誤りがあるときの例外。"""


@dataclass(frozen=True)
class Summary:
    """期間全体の概要。

    Attributes:
        first_month: 最初の月。
        last_month: 最後の月。
        net_amount: 売上金額（マイナスの行を引いた後）。
        gross_amount: プラスの金額の合計（赤伝と、赤伝が取り消した元の伝票は除く）。
        negative_amount: マイナスの金額の合計（返品・値引き。赤伝と、赤伝が取り消した元の伝票は除く。マイナスの値）。
        slips: 伝票の数（基幹の売上集計と同じく、赤伝は 1 件を引く）。
        lines: 明細の数。
        customers: 得意先の数。
        products: 商品の数（商品コードのない行は数えない）。
        reversal_lines: 赤伝（訂正・取消の伝票）の明細の数。
        reversal_amount: 赤伝の明細の金額の合計（元の伝票を打ち消すので、通常はマイナスの値）。
        last_date: 最後の売上日。
    """

    first_month: pd.Period
    last_month: pd.Period
    net_amount: int
    gross_amount: int
    negative_amount: int
    slips: int
    lines: int
    customers: int
    products: int
    reversal_lines: int
    reversal_amount: int
    last_date: date

    @property
    def negative_rate(self) -> float | None:
        """マイナスの金額の率（プラスの金額に対する割合。プラスの金額がなければ None）。

        赤伝（訂正・取消）と、赤伝が取り消した元の伝票は、打ち消し合うので、率の計算から除く（元伝票番号で見つける）。
        訂正や取消が多くても、返品・値引きだけの率になる（赤伝の分は reversal_lines と reversal_amount で分かる）。
        """
        return -self.negative_amount / self.gross_amount if self.gross_amount > 0 else None


@dataclass(frozen=True)
class Forecast:
    """次の月の予測。直近の月の移動平均をそのまま使う単純な予測で、季節性や傾向は見ていない。

    Attributes:
        month: 予測する月。
        amount: 予測する売上金額。
        basis_months: 平均に使った月の数。
    """

    month: pd.Period
    amount: float
    basis_months: int


@dataclass(frozen=True)
class Analysis:
    """分析の結果のまとめ。

    Attributes:
        summary: 期間全体の概要。
        monthly: 月別の推移（monthly_summary の表）。
        forecast: 次の月の予測（月が足りなければ None）。
        abc_customers: 得意先別の ABC 分析（abc_analysis の表）。
        abc_products: 商品別の ABC 分析（abc_analysis の表）。
        threshold_a: A ランクの累積構成比の上限。
        threshold_b: B ランクの累積構成比の上限。
        partial_month: 最後の売上日が月末でないときの、その月（月の途中までのデータ）。月末までそろっていれば None。
    """

    summary: Summary
    monthly: pd.DataFrame
    forecast: Forecast | None
    abc_customers: pd.DataFrame
    abc_products: pd.DataFrame
    threshold_a: float
    threshold_b: float
    partial_month: pd.Period | None


def analyze(sales: pd.DataFrame, threshold_a: float = 0.7, threshold_b: float = 0.9) -> Analysis:
    """売上明細を分析する。

    Args:
        sales: loader.load_files が返す売上明細の表。
        threshold_a: A ランクの累積構成比の上限（既定 70%）。
        threshold_b: B ランクの累積構成比の上限（既定 90%）。

    Returns:
        月別の推移、予測、得意先別・商品別の ABC 分析などをまとめた結果。最後の月が月の途中までのときは、
        その月の値が少なく出るので、予測にはその月を使わない（partial_month にその月が入る）。

    Raises:
        AnalysisError: 明細がないとき、またはランクの基準が 0 < A < B <= 1 でないとき。
    """
    if sales.empty:
        raise AnalysisError("売上明細がありません。")
    monthly = monthly_summary(sales)
    summary = summarize(sales)
    partial_month = None if _is_month_end(summary.last_date) else summary.last_month
    complete = monthly.iloc[:-1] if partial_month is not None else monthly
    return Analysis(
        summary=summary,
        monthly=monthly,
        forecast=forecast_next_month(complete),
        abc_customers=abc_analysis(sales, "customer_code", "customer_name", threshold_a, threshold_b),
        abc_products=abc_analysis(
            _with_product_label(sales),
            "product_code",
            "product_name",
            threshold_a,
            threshold_b,
            with_quantity=True,
        ),
        threshold_a=threshold_a,
        threshold_b=threshold_b,
        partial_month=partial_month,
    )


def _slip_count(sales: pd.DataFrame) -> int:
    """伝票の数。同じ伝票の明細が何行あっても 1 回だけ数え、赤伝は 1 件を引く（基幹の売上集計と同じ）。"""
    reversal = sales["is_reversal"]
    return int(sales.loc[~reversal, "slip_number"].nunique() - sales.loc[reversal, "slip_number"].nunique())


def _without_reversals(sales: pd.DataFrame) -> pd.DataFrame:
    """赤伝の行と、赤伝が取り消した元の伝票の行を除く。訂正・取消は、元の伝票と赤伝で打ち消し合うので、返品と数えない。"""
    reversal = sales["is_reversal"]
    cancelled = sales.loc[reversal & (sales["original_slip_number"] != ""), "original_slip_number"]
    return sales[~reversal & ~sales["slip_number"].isin(cancelled)]


def _is_month_end(day: date) -> bool:
    """その日が月の最後の日か。"""
    return (pd.Timestamp(day) + pd.Timedelta(days=1)).day == 1


def summarize(sales: pd.DataFrame) -> Summary:
    """期間全体の概要を出す。"""
    amount = sales["amount"]
    months = sales["sales_date"].dt.to_period("M")
    reversal = amount[sales["is_reversal"]]
    genuine = _without_reversals(sales)["amount"]
    return Summary(
        first_month=months.min(),
        last_month=months.max(),
        net_amount=int(amount.sum()),
        gross_amount=int(genuine[genuine > 0].sum()),
        negative_amount=int(genuine[genuine < 0].sum()),
        slips=_slip_count(sales),
        lines=len(sales),
        customers=int(sales["customer_code"].nunique()),
        products=int(sales.loc[sales["product_code"] != "", "product_code"].nunique()),
        reversal_lines=len(reversal),
        reversal_amount=int(reversal.sum()),
        last_date=sales["sales_date"].max().date(),
    )


def monthly_summary(sales: pd.DataFrame) -> pd.DataFrame:
    """月ごとの売上の推移を出す。売上のない月も 0 の行として入れる（前年同月や移動平均が月の数でずれないように）。

    返す表（行は月、昇順）の列:
        amount: 売上金額。
        slips: 伝票の数。
        lines: 明細の数。
        gross_amount: プラスの金額の合計（赤伝と、赤伝が取り消した元の伝票は除く）。
        negative_amount: マイナスの金額の合計（返品・値引き。赤伝と取り消された元の伝票は除く。マイナスの値）。
        negative_rate: マイナスの金額の率（プラスの金額が 0 の月は欠損）。
        previous_year_amount: 前年同月の売上金額（前年同月が期間の外なら欠損）。
        year_over_year: 前年同月比（前年同月が 0 以下なら欠損）。
        moving_average: 直近 3 か月の売上金額の平均（3 か月に満たない月は欠損）。
    """
    data = sales.assign(month=sales["sales_date"].dt.to_period("M"))
    genuine = _without_reversals(data)
    grouped = data.groupby("month")
    table = pd.DataFrame(
        {
            "amount": grouped["amount"].sum(),
            "slips": data.groupby("month").apply(_slip_count, include_groups=False),
            "lines": grouped.size(),
            "gross_amount": genuine[genuine["amount"] > 0].groupby("month")["amount"].sum(),
            "negative_amount": genuine[genuine["amount"] < 0].groupby("month")["amount"].sum(),
        }
    )
    months = pd.period_range(table.index.min(), table.index.max(), freq="M", name="month")
    table = table.reindex(months).fillna(0).astype("int64")

    gross = table["gross_amount"]
    table["negative_rate"] = (-table["negative_amount"] / gross).where(gross > 0)
    previous = table["amount"].shift(12)
    table["previous_year_amount"] = previous.astype("Int64")
    table["year_over_year"] = (table["amount"] / previous).where(previous > 0)
    table["moving_average"] = (
        table["amount"].rolling(MOVING_AVERAGE_MONTHS, min_periods=MOVING_AVERAGE_MONTHS).mean()
    )
    return table


def forecast_next_month(monthly: pd.DataFrame) -> Forecast | None:
    """最後の月の次の月の売上を、直近 3 か月の平均として予測する。月が 3 か月に満たなければ None。

    Args:
        monthly: 月別の推移の表（月末までそろった月だけを渡す）。
    """
    if len(monthly) < MOVING_AVERAGE_MONTHS:
        return None
    recent = monthly["amount"].tail(MOVING_AVERAGE_MONTHS)
    return Forecast(
        month=monthly.index[-1] + 1, amount=float(recent.mean()), basis_months=MOVING_AVERAGE_MONTHS
    )


def abc_analysis(
    sales: pd.DataFrame,
    code: str,
    name: str,
    threshold_a: float = 0.7,
    threshold_b: float = 0.9,
    *,
    with_quantity: bool = False,
) -> pd.DataFrame:
    """金額の大きい順に並べて、累積構成比でランク（A・B・C）を付ける。

    ランクは、その行を足す前の累積構成比で決める。A の基準（70%）に届いていなければ A、
    B の基準（90%）に届いていなければ B、それ以外は C（基準ちょうどに届いた次の行から、次のランクになる）。
    合計がプラスでない行（返品が売上より多いなど）は、構成比を出さずに C として末尾に並べる。
    構成比の分母は、プラスの合計だけの合計。基準との比較は、float の誤差が出ないよう Decimal で行う。
    名称は、コードごとに、いちばん新しい売上日の行の名称を使う（名称が途中で変わっても1行にまとめる）。

    Args:
        sales: 売上明細の表。
        code: まとめるキーの列（コード）。
        name: 名称の列。
        threshold_a: A ランクの累積構成比の上限。
        threshold_b: B ランクの累積構成比の上限。
        with_quantity: 数量を単位ごとに足した列（quantity）を付けるか。

    Returns:
        code、name、amount、share、cumulative_share、abc（、quantity）の列がある表。行の名前（順位）は 1 から。

    Raises:
        AnalysisError: 基準が 0 < A < B <= 1 でないとき。
    """
    if not 0 < threshold_a < threshold_b <= 1:
        raise AnalysisError("ランクの基準は 0 < A < B <= 1 にしてください。")

    latest_name = sales.sort_values("sales_date", kind="mergesort").groupby(code)[name].last()
    totals = sales.groupby(code)["amount"].sum().rename_axis("code").reset_index()
    totals.insert(1, "name", totals["code"].map(latest_name))
    totals = totals.sort_values(["amount", "code"], ascending=[False, True], kind="mergesort").reset_index(
        drop=True
    )

    base = sum(int(x) for x in totals["amount"] if x > 0)
    limit_a, limit_b = Decimal(str(threshold_a)) * base, Decimal(str(threshold_b)) * base
    shares: list[float | None] = []
    cumulative: list[float | None] = []
    ranks: list[str] = []
    running = 0
    for amount in (int(x) for x in totals["amount"]):
        if amount <= 0:
            shares.append(None)
            cumulative.append(None)
            ranks.append("C")
            continue
        ranks.append("A" if running < limit_a else "B" if running < limit_b else "C")
        running += amount
        shares.append(amount / base)
        cumulative.append(running / base)
    totals["share"] = pd.Series(shares, dtype="float64")
    totals["cumulative_share"] = pd.Series(cumulative, dtype="float64")
    totals["abc"] = ranks
    if with_quantity:
        quantities = _quantity_texts(sales, code)
        totals["quantity"] = totals["code"].map(quantities)
    totals.index = pd.RangeIndex(1, len(totals) + 1, name="rank")
    return totals


def _with_product_label(sales: pd.DataFrame) -> pd.DataFrame:
    """商品コードのない行を「（商品なし）」としてまとめられるようにする（元の表は変えない）。"""
    empty = sales["product_code"] == ""
    return sales.assign(
        product_code=sales["product_code"].where(~empty, NO_PRODUCT),
        product_name=sales["product_name"].where(~empty, ""),
    )


def _quantity_texts(sales: pd.DataFrame, code: str) -> dict[str, str]:
    """コードごとの数量を、単位ごとに足して文字にする（例「120個、3ケース」）。単位が違うものは足さない。"""
    totals: defaultdict[str, defaultdict[str, Decimal]] = defaultdict(lambda: defaultdict(Decimal))
    for key, unit, quantity in zip(sales[code], sales["unit"], sales["quantity"], strict=True):
        totals[key][unit] += quantity
    # 足して 0 になった単位（出荷と返品が打ち消し合ったものなど）は出さない。
    return {
        key: "、".join(f"{total.normalize():,f}{unit}" for unit, total in sorted(units.items()) if total != 0)
        for key, units in totals.items()
    }
