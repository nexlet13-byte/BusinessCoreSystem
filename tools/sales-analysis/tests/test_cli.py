"""コマンドライン（終了コードと出力）のテスト。"""

from pathlib import Path

import pytest

from sales_analysis import cli
from sales_analysis.report import REPORT_FILE

DATA = str(Path(__file__).parent / "data" / "sales_small.csv")


def test_成功すると0を返しレポートを書く(tmp_path: Path) -> None:
    code = cli.main([DATA, "--out-dir", str(tmp_path / "out")])

    assert code == cli.EXIT_OK
    assert (tmp_path / "out" / REPORT_FILE).exists()


def test_CSVに誤りがあると1を返し何も書かない(tmp_path: Path) -> None:
    bad = tmp_path / "bad.csv"
    bad.write_text("a,b\r\n1,2\r\n", encoding="utf-8")

    assert cli.main([str(bad), "--out-dir", str(tmp_path / "out")]) == cli.EXIT_DATA_ERROR
    assert not (tmp_path / "out").exists()


def test_ファイルがないと1を返す(tmp_path: Path) -> None:
    assert cli.main([str(tmp_path / "none.csv")]) == cli.EXIT_DATA_ERROR


def test_見出しだけのCSVは明細がないので1を返す(tmp_path: Path) -> None:
    empty = tmp_path / "empty.csv"
    empty.write_text("伝票番号,行番号,売上日,得意先コード,得意先名,商品コード,商品名,数量,単位,単価,金額（税抜）,税区分,税率,消費税調整額,赤伝\r\n", encoding="utf-8")

    assert cli.main([str(empty), "--out-dir", str(tmp_path / "out")]) == cli.EXIT_DATA_ERROR


@pytest.mark.parametrize("options", [["--abc-a", "0.9", "--abc-b", "0.7"], ["--abc-a", "0"], ["--abc-b", "1.5"]])
def test_ランクの基準が正しくないと引数の誤りとして2で終わる(options: list[str]) -> None:
    with pytest.raises(SystemExit) as exit_info:
        cli.main([DATA, *options])

    assert exit_info.value.code == 2


def test_ファイルを指定しないと2で終わる() -> None:
    with pytest.raises(SystemExit) as exit_info:
        cli.main([])

    assert exit_info.value.code == 2
