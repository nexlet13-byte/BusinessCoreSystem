"""コマンドライン（終了コードと経過の表示）のテスト。"""

from pathlib import Path

import pytest

from sales_sender import cli
from sales_sender.client import SendError, SendResult

DATA = str(Path(__file__).parent / "data" / "sales_detail.csv")


def test_dry_runは送らずに成功する(monkeypatch: pytest.MonkeyPatch) -> None:
    monkeypatch.setattr(cli, "send_lines", lambda *a, **k: pytest.fail("送ってはいけない"))

    assert cli.main([DATA, "--dry-run"]) == cli.EXIT_OK


def test_CSVに誤りがあると1を返す(tmp_path: Path) -> None:
    bad = tmp_path / "bad.csv"
    bad.write_text("a,b\r\n1,2\r\n", encoding="utf-8")

    assert cli.main([str(bad), "--dry-run"]) == cli.EXIT_CSV_ERROR


def test_ファイルがないと1を返す(tmp_path: Path) -> None:
    assert cli.main([str(tmp_path / "none.csv")]) == cli.EXIT_CSV_ERROR


def test_APIキーがないと2を返す(monkeypatch: pytest.MonkeyPatch) -> None:
    monkeypatch.delenv("SALES_SENDER_API_KEY", raising=False)

    assert cli.main([DATA]) == cli.EXIT_CONFIG_ERROR


def test_送信に成功すると0を返す(monkeypatch: pytest.MonkeyPatch) -> None:
    monkeypatch.setenv("SALES_SENDER_API_KEY", "key")
    monkeypatch.setattr(cli, "send_lines", lambda lines, url, key, **k: SendResult(len(lines), 0))

    assert cli.main([DATA, "--url", "http://example.test/"]) == cli.EXIT_OK


def test_送信に失敗すると3を返す(monkeypatch: pytest.MonkeyPatch) -> None:
    monkeypatch.setenv("SALES_SENDER_API_KEY", "key")

    def fail(*args: object, **kwargs: object) -> SendResult:
        raise SendError("だめ")

    monkeypatch.setattr(cli, "send_lines", fail)

    assert cli.main([DATA]) == cli.EXIT_SEND_ERROR
