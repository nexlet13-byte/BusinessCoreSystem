"""検証済みの売上明細を、WebAPI へまとめて送る。"""

import logging
import time
from collections.abc import Callable, Iterator, Sequence
from dataclasses import dataclass

import httpx

from sales_sender.models import SalesLine

logger = logging.getLogger(__name__)


class SendError(Exception):
    """送信に失敗したときの例外。"""


@dataclass(frozen=True)
class SendResult:
    """送信結果の合計。"""

    accepted: int
    duplicates: int


def chunks(lines: Sequence[SalesLine], size: int) -> Iterator[Sequence[SalesLine]]:
    """明細を、size 件ずつのかたまりに分ける。1回の送信が大きくなりすぎないようにするため。"""
    for start in range(0, len(lines), size):
        yield lines[start : start + size]


def send_lines(
    lines: Sequence[SalesLine],
    url: str,
    api_key: str,
    *,
    batch_size: int = 500,
    retries: int = 3,
    timeout: float = 10.0,
    transport: httpx.BaseTransport | None = None,
    sleep: Callable[[float], None] = time.sleep,
) -> SendResult:
    """明細を batch_size 件ずつ POST する。

    通信エラーとサーバーのエラー（5xx）は、間隔を空けて retries 回まで再試行する。
    入力の誤りや API キーの誤り（4xx）は、再試行しても直らないので、すぐ失敗にする。
    transport と sleep は、テストで本物の通信や待ち時間をなくすために差し替えられる。

    Raises:
        SendError: 送信できなかったとき。
    """
    accepted = duplicates = 0
    with httpx.Client(
        base_url=url, headers={"X-API-Key": api_key}, timeout=timeout, transport=transport
    ) as client:
        for number, batch in enumerate(chunks(lines, batch_size), start=1):
            body = _post_with_retry(client, [line.to_payload() for line in batch], retries, sleep)
            accepted += int(body["accepted"])
            duplicates += int(body["duplicates"])
            logger.info(
                "%d 回目: %d 件送信（登録 %s 件、登録済み %s 件）",
                number,
                len(batch),
                body["accepted"],
                body["duplicates"],
            )
    return SendResult(accepted, duplicates)


def _post_with_retry(
    client: httpx.Client, payload: list[dict[str, object]], retries: int, sleep: Callable[[float], None]
) -> dict[str, object]:
    """1回分を送る。再試行できる失敗は、待ってからやり直す（待ち時間は 1秒、2秒、4秒…と倍にする）。"""
    for attempt in range(1, retries + 1):
        try:
            response = client.post("/sales", json={"lines": payload})
        except httpx.TransportError as ex:
            reason = f"通信できません（{ex}）"
        else:
            if response.status_code < 400:
                return response.json()
            if response.status_code < 500:
                raise SendError(f"受け口に断られました（{response.status_code}）：{response.text}")
            reason = f"サーバーのエラー（{response.status_code}）"

        if attempt == retries:
            raise SendError(f"{retries} 回試しましたが送れませんでした：{reason}")
        wait = 2 ** (attempt - 1)
        logger.warning("%s。%d 秒後に再試行します（%d/%d）。", reason, wait, attempt, retries)
        sleep(wait)
    raise AssertionError("到達しない")  # retries が 0 以下のときの保険
