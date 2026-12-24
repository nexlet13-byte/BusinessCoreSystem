package submission

import (
	"regexp"
	"testing"
	"time"

	"github.com/nexlet13-byte/BusinessCoreSystem/tools/bank-matcher/internal/zengin"
)

var uuidPattern = regexp.MustCompile(`^[0-9a-f]{8}-[0-9a-f]{4}-5[0-9a-f]{3}-[89ab][0-9a-f]{3}-[0-9a-f]{12}$`)

func header() zengin.Header {
	return zengin.Header{BranchCode: "001", DepositType: zengin.DepositOrdinary, AccountNumber: "0001234567"}
}

func deposit() zengin.Deposit {
	return zengin.Deposit{InquiryNumber: "22000001", AccountingDate: time.Date(2026, 12, 22, 0, 0, 0, 0, time.UTC), Line: 5}
}

// 同じ明細は、行番号やファイルが違っても同じ番号になり、UUID の形をしている。
func TestTokenIsStableAndUUID(t *testing.T) {
	a := Token("0005", header(), deposit())
	d := deposit()
	d.Line = 99 // 別のファイルでは行の位置が違う
	b := Token("0005", header(), d)
	if a != b {
		t.Errorf("同じ明細の番号が変わりました: %s と %s", a, b)
	}
	if !uuidPattern.MatchString(a) {
		t.Errorf("UUID の形ではありません: %s", a)
	}
}

// 口座・勘定日・照会番号・定義のどれかが違えば、別の番号になる。口座番号の前の 0 の数は影響しない。
func TestTokenDiffersByEachPart(t *testing.T) {
	base := Token("0005", header(), deposit())
	cases := map[string]string{}
	h := header()
	h.BranchCode = "002"
	cases["支店"] = Token("0005", h, deposit())
	h = header()
	h.DepositType = zengin.DepositCurrent
	cases["預金種目"] = Token("0005", h, deposit())
	h = header()
	h.AccountNumber = "0001234568"
	cases["口座番号"] = Token("0005", h, deposit())
	d := deposit()
	d.InquiryNumber = "22000002"
	cases["照会番号"] = Token("0005", header(), d)
	d = deposit()
	d.AccountingDate = d.AccountingDate.AddDate(0, 1, 0) // 翌月の同じ日（照会番号の日の部分は同じ）
	cases["勘定日"] = Token("0005", header(), d)
	cases["銀行"] = Token("0009", header(), deposit())
	for name, got := range cases {
		if got == base {
			t.Errorf("%s が違うのに、同じ番号になりました", name)
		}
	}
	h = header()
	h.AccountNumber = "1234567"
	if Token("0005", h, deposit()) != base {
		t.Error("口座番号の前の 0 の数で、番号が変わりました")
	}
}

// 送信番号は、一度決めたら変えない（本体に登録済みの明細を、流し直したときに別の番号にしないため）。
// このテストの値が変わるときは、鍵の作り方を変えたということなので、登録済みの明細が二重に登録されないか、必ず確かめる。
func TestTokenGolden(t *testing.T) {
	const want = "6227773f-55f0-5a43-86b2-94e56b58084f"
	if got := Token("0005", header(), deposit()); got != want {
		t.Errorf("送信番号が変わりました: %s（想定 %s）", got, want)
	}
}
