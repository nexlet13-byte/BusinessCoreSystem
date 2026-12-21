"""分析の結果を、HTML のレポート（グラフつき）と集計の CSV にする。"""

import base64
import html
import io
import math
from pathlib import Path

import matplotlib

matplotlib.use("Agg")  # 画面のない環境でも描けるようにする（ファイルに出すだけ）。

import matplotlib.pyplot as plt
import pandas as pd
from matplotlib import font_manager
from matplotlib.figure import Figure

from sales_analysis.analysis import Analysis

#: グラフの日本語に使うフォントの候補（先に見つかったものを使う。どれもなければ、日本語は表示されない）。
FONT_CANDIDATES = ["Yu Gothic", "Meiryo", "Noto Sans CJK JP", "IPAexGothic", "IPAGothic", "MS Gothic"]

#: ABC のランクごとの色。
_RANK_COLORS = {"A": "#2f6fba", "B": "#7aa6d8", "C": "#c9d6e6"}

#: 出力するファイルの名前。
REPORT_FILE = "report.html"
MONTHLY_FILE = "monthly.csv"
CUSTOMERS_FILE = "abc_customers.csv"
PRODUCTS_FILE = "abc_products.csv"


def configure_fonts() -> str | None:
    """日本語を表示できるフォントを探して、matplotlib に設定する。見つかったフォントの名前（なければ None）を返す。"""
    available = {font.name for font in font_manager.fontManager.ttflist}
    for candidate in FONT_CANDIDATES:
        if candidate in available:
            plt.rcParams["font.family"] = candidate
            plt.rcParams["axes.unicode_minus"] = False
            return candidate
    return None


def write_outputs(analysis: Analysis, out_dir: Path) -> list[Path]:
    """レポートと集計の CSV を、出力先のフォルダ（なければ作る）に書く。書いたファイルの一覧を返す。"""
    out_dir.mkdir(parents=True, exist_ok=True)
    paths = {
        MONTHLY_FILE: out_dir / MONTHLY_FILE,
        CUSTOMERS_FILE: out_dir / CUSTOMERS_FILE,
        PRODUCTS_FILE: out_dir / PRODUCTS_FILE,
        REPORT_FILE: out_dir / REPORT_FILE,
    }
    # Excel で開いても文字化けしないよう、BOM 付き UTF-8 で書く。
    monthly_csv(analysis).to_csv(paths[MONTHLY_FILE], encoding="utf-8-sig")
    abc_csv(analysis.abc_customers, "得意先").to_csv(paths[CUSTOMERS_FILE], encoding="utf-8-sig")
    abc_csv(analysis.abc_products, "商品").to_csv(paths[PRODUCTS_FILE], encoding="utf-8-sig")
    paths[REPORT_FILE].write_text(build_html(analysis), encoding="utf-8")
    return list(paths.values())


def monthly_csv(analysis: Analysis) -> pd.DataFrame:
    """月別の集計を、CSV に出す列名（日本語）の表にする。"""
    table = analysis.monthly.copy()
    table.index = table.index.astype(str)
    table.index.name = "月"
    return table.rename(
        columns={
            "amount": "売上金額",
            "slips": "伝票数",
            "lines": "明細数",
            "gross_amount": "プラスの金額",
            "negative_amount": "マイナスの金額",
            "negative_rate": "マイナスの率",
            "previous_year_amount": "前年同月の売上金額",
            "year_over_year": "前年同月比",
            "moving_average": "3か月移動平均",
        }
    )


def abc_csv(table: pd.DataFrame, label: str) -> pd.DataFrame:
    """ABC 分析の表を、CSV に出す列名（日本語）の表にする。"""
    return table.rename(
        columns={
            "code": f"{label}コード",
            "name": f"{label}名",
            "amount": "売上金額",
            "share": "構成比",
            "cumulative_share": "累積構成比",
            "abc": "ランク",
            "quantity": "数量",
        }
    ).rename_axis("順位")


def build_html(analysis: Analysis) -> str:
    """グラフと表をまとめた、1枚の HTML を作る（グラフは画像を埋め込むので、ファイルは1つで完結する）。"""
    configure_fonts()
    summary = analysis.summary
    rate = summary.negative_rate
    parts = [
        "<!DOCTYPE html><html lang='ja'><head><meta charset='utf-8'><title>売上分析レポート</title>",
        _STYLE,
        "</head><body>",
        "<h1>売上分析レポート</h1>",
        (
            f"<p class='note'>期間 {summary.first_month}〜{summary.last_month}。金額は税抜の円。"
            "返品・値引き・赤伝はマイナスの金額として売上から引いています。</p>"
        ),
        "<h2>概要</h2>",
        "<table class='kv'>",
        _row("売上金額", _yen(summary.net_amount)),
        _row("プラスの金額", _yen(summary.gross_amount)),
        _row("マイナスの金額（返品・値引き・赤伝）", f"{_yen(summary.negative_amount)}（{_percent(rate)}）"),
        _row("伝票数 / 明細数", f"{summary.slips:,} / {summary.lines:,}"),
        _row("得意先数 / 商品数", f"{summary.customers:,} / {summary.products:,}"),
        "</table>",
        "<h2>月別の推移</h2>",
        _image(monthly_chart(analysis)),
        _forecast_html(analysis),
        _monthly_table(analysis),
        f"<h2>得意先別の ABC 分析</h2>{_abc_note(analysis)}",
        _image(pareto_chart(analysis.abc_customers, "得意先別の売上（パレート図）")),
        _abc_table(analysis.abc_customers, "得意先", with_quantity=False),
        f"<h2>商品別の ABC 分析</h2>{_abc_note(analysis)}",
        _image(pareto_chart(analysis.abc_products, "商品別の売上（パレート図）")),
        _abc_table(analysis.abc_products, "商品", with_quantity=True),
        "</body></html>",
    ]
    return "\n".join(parts)


def monthly_chart(analysis: Analysis) -> Figure:
    """月別の売上（棒）、前年同月（折れ線）、3 か月移動平均（折れ線）のグラフを描く。"""
    monthly = analysis.monthly
    labels = [str(month) for month in monthly.index]
    fig, ax = plt.subplots(figsize=(11, 4.2))
    ax.bar(labels, monthly["amount"] / 10_000, color="#7aa6d8", label="売上金額")
    ax.plot(labels, monthly["moving_average"] / 10_000, color="#d9822b", marker="o", label="3か月移動平均")
    previous = monthly["previous_year_amount"].astype("float64") / 10_000
    if previous.notna().any():
        ax.plot(labels, previous, color="#555555", linestyle="--", label="前年同月")
    ax.set_ylabel("万円")
    ax.set_title("月別の売上")
    ax.legend(loc="upper left")
    step = max(1, math.ceil(len(labels) / 18))
    ax.set_xticks(range(0, len(labels), step))
    ax.set_xticklabels(labels[::step], rotation=45, ha="right")
    fig.tight_layout()
    return fig


def pareto_chart(table: pd.DataFrame, title: str) -> Figure:
    """金額の棒（ランクごとの色）と、累積構成比の折れ線（パレート図）を描く。プラスの金額の行だけを描く。"""
    shown = table[table["share"].notna()].head(30)
    fig, ax = plt.subplots(figsize=(11, 4.2))
    ax.bar(
        [str(code) for code in shown["code"]],
        shown["amount"] / 10_000,
        color=[_RANK_COLORS[rank] for rank in shown["abc"]],
    )
    ax.set_ylabel("万円")
    ax.set_title(title + ("（上位30件）" if len(table) > 30 else ""))
    ax.tick_params(axis="x", rotation=60)
    line = ax.twinx()
    line.plot([str(code) for code in shown["code"]], shown["cumulative_share"] * 100, color="#d9822b", marker="o")
    line.set_ylim(0, 105)
    line.set_ylabel("累積構成比（%）")
    fig.tight_layout()
    return fig


def _image(fig: Figure) -> str:
    """グラフを画像（PNG）にして、HTML に埋め込む形にする。描いたあとは、メモリを解放する。"""
    buffer = io.BytesIO()
    fig.savefig(buffer, format="png", dpi=100)
    plt.close(fig)
    return f"<img alt='グラフ' src='data:image/png;base64,{base64.b64encode(buffer.getvalue()).decode('ascii')}'>"


def _forecast_html(analysis: Analysis) -> str:
    """次の月の予測の説明を作る。予測できなければ、その理由。"""
    forecast = analysis.forecast
    if forecast is None:
        return "<p class='note'>月が3か月に満たないため、予測は出していません。</p>"
    return (
        f"<p class='note'>次の月（{forecast.month}）の予測：{_yen(round(forecast.amount))}。"
        f"直近{forecast.basis_months}か月の平均をそのまま使った単純な予測で、季節性や傾向は見ていません。</p>"
    )


def _monthly_table(analysis: Analysis) -> str:
    """月別の表を HTML にする。"""
    head = "".join(f"<th>{h}</th>" for h in ["月", "売上金額", "伝票数", "前年同月", "前年同月比", "3か月移動平均", "マイナスの率"])
    rows = []
    for month, row in analysis.monthly.iterrows():
        previous = row["previous_year_amount"]
        rows.append(
            "<tr>"
            f"<td>{month}</td><td class='n'>{_yen(row['amount'])}</td><td class='n'>{int(row['slips']):,}</td>"
            f"<td class='n'>{'' if pd.isna(previous) else _yen(previous)}</td>"
            f"<td class='n'>{_percent(row['year_over_year'])}</td>"
            f"<td class='n'>{'' if pd.isna(row['moving_average']) else _yen(round(row['moving_average']))}</td>"
            f"<td class='n'>{_percent(row['negative_rate'])}</td></tr>"
        )
    return f"<table class='data'><tr>{head}</tr>{''.join(rows)}</table>"


def _abc_note(analysis: Analysis) -> str:
    """ランクの基準の説明を作る。"""
    a, b = analysis.threshold_a, analysis.threshold_b
    return (
        f"<p class='note'>金額の大きい順に並べ、累積構成比が {a:.0%} に届くまでを A、{b:.0%} に届くまでを B、残りを C としています。"
        "合計がプラスでないものは C の末尾です。</p>"
    )


def _abc_table(table: pd.DataFrame, label: str, *, with_quantity: bool) -> str:
    """ABC 分析の表を HTML にする。"""
    headings = ["順位", f"{label}コード", f"{label}名", "売上金額", "構成比", "累積構成比", "ランク"]
    if with_quantity:
        headings.append("数量")
    head = "".join(f"<th>{h}</th>" for h in headings)
    rows = []
    for rank, row in table.iterrows():
        cells = [
            f"<td class='n'>{rank}</td>",
            f"<td>{html.escape(str(row['code']))}</td>",
            f"<td>{html.escape(str(row['name']))}</td>",
            f"<td class='n'>{_yen(row['amount'])}</td>",
            f"<td class='n'>{_percent(row['share'])}</td>",
            f"<td class='n'>{_percent(row['cumulative_share'])}</td>",
            f"<td class='rank-{row['abc']}'>{row['abc']}</td>",
        ]
        if with_quantity:
            cells.append(f"<td>{html.escape(str(row['quantity']))}</td>")
        rows.append(f"<tr>{''.join(cells)}</tr>")
    return f"<table class='data'><tr>{head}</tr>{''.join(rows)}</table>"


def _row(label: str, value: str) -> str:
    """概要の表の1行。"""
    return f"<tr><th>{html.escape(label)}</th><td>{html.escape(value)}</td></tr>"


def _yen(value: float) -> str:
    """金額を「1,234円」の形にする（マイナスは「-1,234円」）。"""
    return f"{int(value):,}円"


def _percent(value: float | None) -> str:
    """割合を「12.3%」の形にする。欠損や None は空にする。"""
    return "" if value is None or pd.isna(value) else f"{value:.1%}"


_STYLE = """<style>
body { font-family: 'Yu Gothic', Meiryo, sans-serif; margin: 2rem auto; max-width: 1100px; color: #222; }
h1 { font-size: 1.6rem; } h2 { margin-top: 2rem; font-size: 1.25rem; border-bottom: 2px solid #7aa6d8; }
.note { color: #555; font-size: 0.9rem; }
table { border-collapse: collapse; margin: 0.8rem 0; font-size: 0.85rem; }
th, td { border: 1px solid #ccc; padding: 3px 8px; }
th { background: #eef3f9; } .n { text-align: right; } img { max-width: 100%; }
.kv th { text-align: left; width: 22rem; }
.rank-A { background: #cfe0f4; } .rank-B { background: #e6eef8; }
</style>"""
