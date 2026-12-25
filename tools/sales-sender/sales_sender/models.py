"""売上明細1行分のデータ。CSV を読む側と送る側で共通に使う。"""

from dataclasses import dataclass
from datetime import date
from decimal import Decimal


@dataclass(frozen=True)
class SalesLine:
    """売上明細の1行。

    金額と数量は、小数の誤差が出ないように float ではなく Decimal で持つ。
    赤伝（取消）の行は数量・金額がマイナスで、is_reversal が True になる。
    """

    slip_number: str
    line_no: int
    sales_date: date
    customer_code: str
    customer_name: str
    product_code: str
    product_name: str
    quantity: Decimal
    unit: str
    unit_price: Decimal
    amount: Decimal
    tax_category: str
    tax_rate: Decimal
    tax_adjustment: Decimal
    is_reversal: bool
    #: 単価が税込（内税）の行か。税込の行は、単価・数量と金額（税抜）が合わない。
    is_tax_inclusive: bool = False
    #: 基準の金額（数量×単価。税込の行は税込、税抜の行は税抜）。
    basis_amount: Decimal | None = None
    #: 元伝票番号。赤伝は取り消した伝票の番号、返品・調整の行は行に指定した元の伝票の番号（なければ空）。
    original_slip_number: str = ""

    @property
    def key(self) -> tuple[str, int]:
        """同じ明細かどうかを決めるキー（伝票番号と行番号）。再送しても二重に登録しないために使う。"""
        return (self.slip_number, self.line_no)

    def to_payload(self) -> dict[str, object]:
        """WebAPI に送る JSON の形にする。

        Decimal は JSON の数値にすると誤差が出うるので、文字列で送る。
        """
        return {
            "slip_number": self.slip_number,
            "line_no": self.line_no,
            "sales_date": self.sales_date.isoformat(),
            "customer_code": self.customer_code,
            "customer_name": self.customer_name,
            "product_code": self.product_code,
            "product_name": self.product_name,
            "quantity": str(self.quantity),
            "unit": self.unit,
            "unit_price": str(self.unit_price),
            "amount": str(self.amount),
            "tax_category": self.tax_category,
            "tax_rate": str(self.tax_rate),
            "tax_adjustment": str(self.tax_adjustment),
            "is_reversal": self.is_reversal,
            "is_tax_inclusive": self.is_tax_inclusive,
            "basis_amount": None if self.basis_amount is None else str(self.basis_amount),
            "original_slip_number": self.original_slip_number,
        }
