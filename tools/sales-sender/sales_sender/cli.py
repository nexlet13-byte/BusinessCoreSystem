"""コマンドラインの入口。

使い方::

    python -m sales_sender 売上明細.csv --dry-run     # 読んで検証するだけ（送らない）
    python -m sales_sender 売上明細.csv                # 検証して送る

終了コード: 0 = 成功、1 = CSV の誤り、2 = 設定の不足、3 = 送信の失敗。
"""

import argparse
import logging
import sys
from collections.abc import Sequence
from pathlib import Path

from sales_sender.client import SendError, send_lines
from sales_sender.config import ConfigError, load_settings
from sales_sender.reader import CsvFormatError, read_file

logger = logging.getLogger("sales_sender")

EXIT_OK = 0
EXIT_CSV_ERROR = 1
EXIT_CONFIG_ERROR = 2
EXIT_SEND_ERROR = 3


def _positive_int(value: str) -> int:
    """argparse 用：1 以上の整数だけを受け付ける。"""
    number = int(value)
    if number < 1:
        raise argparse.ArgumentTypeError("1 以上にしてください。")
    return number


def build_parser() -> argparse.ArgumentParser:
    """コマンドラインの引数の定義を作る。"""
    parser = argparse.ArgumentParser(
        prog="sales_sender", description="基幹システムの売上明細 CSV を WebAPI へ送る。"
    )
    parser.add_argument("csv_file", type=Path, help="基幹システムが出力した売上明細 CSV")
    parser.add_argument(
        "--url", help="受け口の URL（省略時は環境変数 SALES_SENDER_URL、なければ http://127.0.0.1:8000）"
    )
    parser.add_argument("--batch-size", type=_positive_int, default=500, help="1回に送る件数（既定 500）")
    parser.add_argument("--dry-run", action="store_true", help="CSV を読んで検証するだけで、送らない")
    parser.add_argument("-v", "--verbose", action="store_true", help="詳しい経過も表示する")
    return parser


def main(argv: Sequence[str] | None = None) -> int:
    """売上明細 CSV を読んで、検証し、送る。終了コードを返す。"""
    args = build_parser().parse_args(argv)
    logging.basicConfig(
        level=logging.DEBUG if args.verbose else logging.INFO,
        format="%(asctime)s %(levelname)s %(message)s",
        stream=sys.stderr,
    )

    try:
        lines = read_file(args.csv_file)
    except OSError as ex:
        logger.error("ファイルを開けません：%s", ex)
        return EXIT_CSV_ERROR
    except CsvFormatError as ex:
        logger.error("%s", ex)
        for error in ex.errors:
            logger.error("  %s", error)
        return EXIT_CSV_ERROR
    logger.info("%d 件の明細を読みました。", len(lines))

    if args.dry_run:
        logger.info("--dry-run なので、送信はしません。")
        return EXIT_OK

    try:
        settings = load_settings(args.url)
        result = send_lines(lines, settings.url, settings.api_key, batch_size=args.batch_size)
    except ConfigError as ex:
        logger.error("%s", ex)
        return EXIT_CONFIG_ERROR
    except SendError as ex:
        logger.error("%s", ex)
        return EXIT_SEND_ERROR

    logger.info("送信しました。登録 %d 件、登録済みのため除外 %d 件。", result.accepted, result.duplicates)
    return EXIT_OK
