"""設定の読み込みのテスト。"""

import pytest

from sales_sender.config import DEFAULT_URL, ConfigError, load_settings


def test_APIキーがないと設定エラーにする() -> None:
    with pytest.raises(ConfigError):
        load_settings(environ={})


def test_URLは引数_環境変数_既定値の順に使う() -> None:
    env = {"SALES_SENDER_API_KEY": "k", "SALES_SENDER_URL": "http://env/"}

    assert load_settings("http://arg", environ=env).url == "http://arg"
    assert load_settings(environ=env).url == "http://env"
    assert load_settings(environ={"SALES_SENDER_API_KEY": "k"}).url == DEFAULT_URL
