"""コマンドラインの入口。

使い方::

    python -m sales_analysis 売上明細.csv                           # out/ にレポートを出す
    python -m sales_analysis 2026.csv 2027.csv --out-dir 結果        # 複数の CSV をまとめて分析する
    python -m sales_analysis 売上明細.csv --abc-a 0.8 --abc-b 0.95   # ランクの基準を変える

終了コード: 0 = 成功、1 = CSV や分析の誤り、2 = 引数の誤り。
"""

import argparse
import logging
import sys
from collections.abc import Sequence
from pathlib import Path

from sales_analysis.analysis import AnalysisError, analyze
from sales_analysis.loader import CsvFormatError, load_files
from sales_analysis.report import write_outputs

logger = logging.getLogger("sales_analysis")

EXIT_OK = 0
EXIT_DATA_ERROR = 1


def build_parser() -> argparse.ArgumentParser:
    """コマンドラインの引数の定義を作る。"""
    parser = argparse.ArgumentParser(prog="sales_analysis", description="基幹システムの売上明細 CSV を分析して、レポートを出す。")
    parser.add_argument("csv_files", nargs="+", type=Path, help="基幹システムが出力した売上明細 CSV（複数可）")
    parser.add_argument("--out-dir", type=Path, default=Path("out"), help="出力先のフォルダ（既定 out。なければ作る）")
    parser.add_argument("--abc-a", type=float, default=0.7, help="A ランクの累積構成比の上限（既定 0.7）")
    parser.add_argument("--abc-b", type=float, default=0.9, help="B ランクの累積構成比の上限（既定 0.9）")
    parser.add_argument("-v", "--verbose", action="store_true", help="詳しい経過も表示する")
    return parser


def main(argv: Sequence[str] | None = None) -> int:
    """売上明細 CSV を読んで、分析して、レポートを書く。終了コードを返す。"""
    parser = build_parser()
    args = parser.parse_args(argv)
    if not 0 < args.abc_a < args.abc_b <= 1:
        parser.error("--abc-a と --abc-b は 0 < A < B <= 1 にしてください。")
    logging.basicConfig(
        level=logging.DEBUG if args.verbose else logging.INFO,
        format="%(asctime)s %(levelname)s %(message)s",
        stream=sys.stderr,
    )

    try:
        sales = load_files(args.csv_files)
        logger.info("%d 件の明細を読みました。", len(sales))
        analysis = analyze(sales, args.abc_a, args.abc_b)
    except OSError as ex:
        logger.error("ファイルを開けません：%s", ex)
        return EXIT_DATA_ERROR
    except CsvFormatError as ex:
        logger.error("%s", ex)
        for error in ex.errors:
            logger.error("  %s", error)
        return EXIT_DATA_ERROR
    except AnalysisError as ex:
        logger.error("%s", ex)
        return EXIT_DATA_ERROR

    for path in write_outputs(analysis, args.out_dir):
        logger.info("書きました：%s", path)
    return EXIT_OK
