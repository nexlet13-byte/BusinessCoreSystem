"""設定。URL や API キーは環境変数から読み、コードやリポジトリには書かない。"""

import os
from dataclasses import dataclass

DEFAULT_URL = "http://127.0.0.1:8000"


class ConfigError(Exception):
    """設定が足りない・正しくないときの例外。"""


@dataclass(frozen=True)
class Settings:
    """送信ツールの設定。"""

    url: str
    api_key: str


def load_settings(url: str | None = None, environ: dict[str, str] | None = None) -> Settings:
    """設定を読み込む。

    Args:
        url: コマンドラインで指定された送り先（なければ環境変数 SALES_SENDER_URL、それもなければ既定値）。
        environ: 環境変数（テストで差し替えるために引数にしてある。省略すると本物の環境変数）。

    Raises:
        ConfigError: API キー（環境変数 SALES_SENDER_API_KEY）が設定されていないとき。
    """
    env = os.environ if environ is None else environ
    api_key = env.get("SALES_SENDER_API_KEY", "").strip()
    if not api_key:
        raise ConfigError("環境変数 SALES_SENDER_API_KEY に、受け口の API キーを設定してください。")
    return Settings(url=(url or env.get("SALES_SENDER_URL") or DEFAULT_URL).rstrip("/"), api_key=api_key)
