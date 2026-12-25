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
    empty.write_text(
        "伝票番号,行番号,売上日,得意先コード,得意先名,商品コード,商品名,数量,単位,単価,金額（税抜）,税区分,税率,消費税調整額,赤伝,単価の基準,基準の金額,元伝票番号\r\n",
        encoding="utf-8",
    )

    assert cli.main([str(empty), "--out-dir", str(tmp_path / "out")]) == cli.EXIT_DATA_ERROR


@pytest.mark.parametrize(
    "options", [["--abc-a", "0.9", "--abc-b", "0.7"], ["--abc-a", "0"], ["--abc-b", "1.5"]]
)
def test_ランクの基準が正しくないと引数の誤りとして2で終わる(options: list[str]) -> None:
    with pytest.raises(SystemExit) as exit_info:
        cli.main([DATA, *options])

    assert exit_info.value.code == 2


def test_ファイルを指定しないと2で終わる() -> None:
    with pytest.raises(SystemExit) as exit_info:
        cli.main([])

    assert exit_info.value.code == 2


def test_出力先に書けないと1を返す(tmp_path: Path, monkeypatch: pytest.MonkeyPatch) -> None:
    def denied(_analysis, _out_dir):
        raise PermissionError("開いています")

    monkeypatch.setattr(cli, "write_outputs", denied)

    assert cli.main([DATA, "--out-dir", str(tmp_path / "out")]) == cli.EXIT_DATA_ERROR


def test_月の途中で終わるデータには警告を出す(tmp_path: Path, caplog: pytest.LogCaptureFixture) -> None:
    partial = tmp_path / "partial.csv"
    text = Path(DATA).read_text(encoding="utf-8").replace("2027-03-31", "2027-03-15")
    partial.write_text(text, encoding="utf-8", newline="")

    with caplog.at_level("WARNING", logger="sales_analysis"):
        code = cli.main([str(partial), "--out-dir", str(tmp_path / "out")])

    assert code == cli.EXIT_OK
    assert "月末ではありません" in caplog.text


def test_グラフのライブラリのログは出さない(tmp_path: Path, caplog: pytest.LogCaptureFixture) -> None:
    with caplog.at_level("DEBUG"):
        cli.main([DATA, "--out-dir", str(tmp_path / "out"), "-v"])

    assert not [r for r in caplog.records if r.name.startswith("matplotlib") and r.levelname != "WARNING"]
