// Package report は、読み取りと照合の結果を、レポート（文字と JSON）にまとめる。
package report

import (
	"encoding/json"
	"fmt"
	"io"
	"strings"
	"text/tabwriter"
	"time"

	"github.com/nexlet13-byte/BusinessCoreSystem/tools/bank-matcher/internal/matcher"
	"github.com/nexlet13-byte/BusinessCoreSystem/tools/bank-matcher/internal/submission"
	"github.com/nexlet13-byte/BusinessCoreSystem/tools/bank-matcher/internal/zengin"
)

// Outcome は、入金明細1件の扱い。
type Outcome string

const (
	// OutcomeRegister は、自動で登録する（--commit のときだけ、本体に登録する）。
	OutcomeRegister Outcome = "register"
	// OutcomeHold は、未消込として本体に預け、人が確定する。
	OutcomeHold Outcome = "hold"
	// OutcomeIgnored は、振込ではない入金など、対象外。
	OutcomeIgnored Outcome = "ignored"
	// OutcomeReview は、銀行の訂正など、人の確認が要る。登録も預けもしない。
	OutcomeReview Outcome = "review"
)

// label は、文字のレポートに出す表示名。
var label = map[Outcome]string{
	OutcomeRegister: "登録（予定）",
	OutcomeHold:     "未消込に預ける",
	OutcomeIgnored:  "対象外",
	OutcomeReview:   "要確認",
}

// transactionKinds は、取引区分の表示名（三菱UFJ銀行の仕様）。
var transactionKinds = map[string]string{
	"10": "現金", "11": "振込", "12": "他店券入金", "13": "交換", "14": "振替", "18": "その他", "19": "訂正",
}

// Entry は、入金明細1件の結果。
type Entry struct {
	// Line は、ファイルのレコード番号。
	Line int `json:"line"`
	// InquiryNumber は、銀行の照会番号。
	InquiryNumber string `json:"inquiryNumber"`
	// Date は、入金日（預入・払出日）。
	Date string `json:"date"`
	// AccountingDate は、勘定日。
	AccountingDate string `json:"accountingDate"`
	// SubmissionToken は、この明細の送信番号（口座・勘定日・照会番号から決まる固定の UUID）。
	SubmissionToken string `json:"submissionToken"`
	// Amount は、金額（円）。
	Amount int64 `json:"amount"`
	// Payer は、振込依頼人名。
	Payer string `json:"payer"`
	// Outcome は、扱い。
	Outcome Outcome `json:"outcome"`
	// CustomerID、CustomerCode、CustomerName は、特定した請求先。
	CustomerID   int    `json:"customerId,omitempty"`
	CustomerCode string `json:"customerCode,omitempty"`
	CustomerName string `json:"customerName,omitempty"`
	// Tier は、名前の一致の強さ。
	Tier string `json:"tier,omitempty"`
	// Fee は、差し引かれた振込手数料。
	Fee int64 `json:"fee,omitempty"`
	// Detail は、理由や補足。
	Detail string `json:"detail,omitempty"`
	// FinancialEDI は、金融 EDI 情報が付いているか。
	FinancialEDI bool `json:"financialEdi,omitempty"`
	// Result は、本体への登録・預けの結果（--commit のときだけ）。ResultRegistered などの値。
	Result Result `json:"result,omitempty"`
	// ReceiptNumber は、登録した入金の番号（登録したとき）。
	ReceiptNumber string `json:"receiptNumber,omitempty"`
	// Error は、失敗した理由（Result が ResultFailed のとき）。
	Error string `json:"error,omitempty"`
}

// Result は、本体への登録・預けの結果。
type Result string

const (
	// ResultRegistered は、入金を新しく登録した。
	ResultRegistered Result = "registered"
	// ResultAlreadyRegistered は、同じ送信番号の入金が登録済みだった（流し直しなど）。
	ResultAlreadyRegistered Result = "already-registered"
	// ResultDeposited は、未消込の入金として新しく預けた。
	ResultDeposited Result = "deposited"
	// ResultAlreadyDeposited は、同じ送信番号で預けてあった（流し直しなど）。
	ResultAlreadyDeposited Result = "already-deposited"
	// ResultFailed は、本体への登録・預けに失敗した。
	ResultFailed Result = "failed"
)

// resultLabel は、文字のレポートに出す結果の表示名。
var resultLabel = map[Result]string{
	ResultRegistered: "登録しました", ResultAlreadyRegistered: "登録済み", ResultDeposited: "預けました",
	ResultAlreadyDeposited: "預け済み", ResultFailed: "失敗",
}

// AccountReport は、口座ごとの結果。
type AccountReport struct {
	// Label は、口座の表示名。
	Label string `json:"label"`
	// Skipped は、対象外の理由。
	Skipped string `json:"skipped,omitempty"`
	// BankAccountID は、本体の自社の銀行口座の Id（本体の口座と引き当てたとき）。
	BankAccountID int `json:"bankAccountId,omitempty"`
	// Fatal は、この口座を処理しなかった理由。
	Fatal []zengin.Issue `json:"fatal,omitempty"`
	// Issues は、読み飛ばした行。
	Issues []zengin.Issue `json:"issues,omitempty"`
	// Entries は、入金明細ごとの結果。
	Entries []Entry `json:"entries"`
	// OutgoingSkipped は、読み飛ばした出金の件数。
	OutgoingSkipped int `json:"outgoingSkipped"`
}

// Report は、ファイル全体のレポート。
type Report struct {
	// Layout は、読み取りに使った定義。
	Layout string `json:"layout"`
	// Fatal は、ファイル全体の問題。
	Fatal []zengin.Issue `json:"fatal,omitempty"`
	// Accounts は、口座ごとの結果。
	Accounts []AccountReport `json:"accounts"`
}

// Build は、読み取ったファイルを照合して、レポートを作る。
//
// 入金1件ごとの判定（matcher）のあとに、ファイルの全体を見て、安全側に直す。
//   - ファイル全体が処理できない（file.Fatal がある）ときは、どの口座も判定しない。
//   - 銀行の訂正（取引区分19）がある口座では、登録（予定）を、すべて「預ける」にする（どの入金の訂正か分からないため）。
//   - 同じ請求先への登録（予定）が、ファイル全体（口座をまたぐ）で2件以上あるときは、すべて「預ける」にする
//     （同じ入金残に対して、1件ずつ判定しているので、そのままだと二重に登録される）。
func Build(file *zengin.File, m *matcher.Matcher) Report {
	return BuildWith(file, m, nil)
}

// BuildWith は、Build に加えて、口座ごとの本体の銀行口座の Id（accountIDs）を結果に付ける。
// accountIDs が nil でないときは、そこにない口座（本体の口座と引き当てられなかった口座）は、処理しない口座として報告する。
func BuildWith(file *zengin.File, m *matcher.Matcher, accountIDs map[*zengin.Account]int) Report {
	rep := Report{Layout: file.Layout, Fatal: file.Fatal, Accounts: []AccountReport{}}
	for _, acc := range file.Accounts {
		ar := AccountReport{
			Label: accountLabel(acc.Header), Skipped: acc.Skipped, Fatal: acc.Fatal, Issues: acc.Issues, Entries: []Entry{},
		}
		if accountIDs != nil && acc.Skipped == "" {
			if id, ok := accountIDs[acc]; ok {
				ar.BankAccountID = id
			} else {
				ar.Fatal = append(append([]zengin.Issue{}, ar.Fatal...), zengin.Issue{Message: "本体の自社の銀行口座に、この口座（支店・預金種目・口座番号）の登録がありません"})
			}
		}
		if len(ar.Fatal) == 0 && acc.Skipped == "" && len(file.Fatal) == 0 {
			for _, d := range acc.Deposits {
				if entry, ok := judge(d, m); ok {
					entry.SubmissionToken = submission.Token(file.BankCode, acc.Header, d)
					ar.Entries = append(ar.Entries, entry)
				} else {
					ar.OutgoingSkipped++
				}
			}
			holdRegistersIfCorrection(&ar)
		}
		rep.Accounts = append(rep.Accounts, ar)
	}
	holdDuplicateCustomers(&rep)
	return rep
}

// hold は、登録（予定）を「預ける」に直す。
func (e *Entry) hold(detail string) {
	e.Outcome, e.Fee, e.Detail = OutcomeHold, 0, detail
}

// holdRegistersIfCorrection は、口座に銀行の訂正があれば、登録（予定）をすべて預ける。
func holdRegistersIfCorrection(ar *AccountReport) {
	hasCorrection := false
	for _, e := range ar.Entries {
		hasCorrection = hasCorrection || e.Outcome == OutcomeReview
	}
	if !hasCorrection {
		return
	}
	for i := range ar.Entries {
		if ar.Entries[i].Outcome == OutcomeRegister {
			ar.Entries[i].hold("同じ口座に銀行の訂正があるため、確認が必要です")
		}
	}
}

// holdDuplicateCustomers は、同じ請求先への登録（予定）が複数あれば、すべて預ける。
func holdDuplicateCustomers(rep *Report) {
	counts := map[int]int{}
	for _, a := range rep.Accounts {
		for _, e := range a.Entries {
			if e.Outcome == OutcomeRegister {
				counts[e.CustomerID]++
			}
		}
	}
	for ai := range rep.Accounts {
		for ei := range rep.Accounts[ai].Entries {
			e := &rep.Accounts[ai].Entries[ei]
			if e.Outcome == OutcomeRegister && counts[e.CustomerID] > 1 {
				e.hold(fmt.Sprintf("同じ請求先への入金がファイルの中に%d件あるため、確認が必要です", counts[e.CustomerID]))
			}
		}
	}
}

// accountLabel は、口座の表示名を作る。
func accountLabel(h zengin.Header) string {
	kind := "預金種目" + string(h.DepositType)
	switch h.DepositType {
	case zengin.DepositOrdinary:
		kind = "普通"
	case zengin.DepositCurrent:
		kind = "当座"
	}
	number := strings.TrimLeft(h.AccountNumber, "0")
	if number == "" {
		number = "0"
	}
	return fmt.Sprintf("支店%s %s %s", h.BranchCode, kind, number)
}

// judge は、データレコード1件を判定する。出金で読み飛ばすときは ok が false。
func judge(d zengin.Deposit, m *matcher.Matcher) (entry Entry, ok bool) {
	entry = Entry{
		Line: d.Line, InquiryNumber: d.InquiryNumber, Date: d.TransactionDate.Format(time.DateOnly),
		AccountingDate: d.AccountingDate.Format(time.DateOnly),
		Amount:         d.Amount, Payer: d.PayerName, FinancialEDI: d.HasFinancialEDI(),
	}
	switch {
	case d.Kind == zengin.KindCorrection:
		direction := "入金の訂正（出金として届く）"
		if d.Incoming {
			direction = "出金の訂正（入金として届く）"
		}
		entry.Outcome = OutcomeReview
		entry.Detail = "銀行からの訂正です。" + direction + "。登録済みの入金を確認してください"
		return entry, true
	case !d.Incoming:
		return entry, false
	case d.Kind != zengin.KindTransfer:
		name := transactionKinds[d.Kind]
		if name == "" {
			name = "不明"
		}
		entry.Outcome = OutcomeIgnored
		entry.Detail = fmt.Sprintf("振込ではない入金です（取引区分 %s %s）", d.Kind, name)
		return entry, true
	}

	r := m.Match(d.PayerName, d.Amount)
	if r.Customer != nil {
		entry.CustomerID, entry.CustomerCode, entry.CustomerName = r.Customer.ID, r.Customer.Code, r.Customer.Name
	}
	if r.Tier != matcher.TierNone {
		entry.Tier = r.Tier.String()
	}
	if r.Decision == matcher.Register {
		entry.Outcome, entry.Fee = OutcomeRegister, r.Fee
		return entry, true
	}
	entry.Outcome = OutcomeHold
	entry.Detail = string(r.Reason)
	switch r.Reason {
	case matcher.ReasonAmbiguous:
		codes := make([]string, 0, len(r.Candidates))
		for _, c := range r.Candidates {
			codes = append(codes, c.Code)
		}
		entry.Detail += "（候補 " + strings.Join(codes, "、") + "）"
	case matcher.ReasonShort, matcher.ReasonOver:
		entry.Detail += fmt.Sprintf("（入金残との差 %d円）", r.Difference)
	}
	return entry, true
}

// Counts は、扱いごとの件数。
func (r Report) Counts() map[Outcome]int {
	counts := map[Outcome]int{}
	for _, a := range r.Accounts {
		for _, e := range a.Entries {
			counts[e.Outcome]++
		}
	}
	return counts
}

// ResultCounts は、本体への登録・預けの結果ごとの件数（--commit のときだけ、結果がある）。
func (r Report) ResultCounts() map[Result]int {
	counts := map[Result]int{}
	for _, a := range r.Accounts {
		for _, e := range a.Entries {
			if e.Result != "" {
				counts[e.Result]++
			}
		}
	}
	return counts
}

// ExitCode は、終了コードを返す。
// 0=すべて処理できた、1=読めない行・処理しなかった口座・登録に失敗した行・要確認（銀行の訂正）がある、2=ファイル全体が処理できない。
// 「預ける」は通常の結果なので、0 のまま。
func (r Report) ExitCode() int {
	if len(r.Fatal) > 0 {
		return 2
	}
	for _, a := range r.Accounts {
		if len(a.Fatal) > 0 || len(a.Issues) > 0 {
			return 1
		}
		for _, e := range a.Entries {
			if e.Outcome == OutcomeReview || e.Result == ResultFailed {
				return 1
			}
		}
	}
	return 0
}

// WriteJSON は、レポートを JSON で書く。
func WriteJSON(w io.Writer, r Report) error {
	enc := json.NewEncoder(w)
	enc.SetIndent("", "  ")
	return enc.Encode(r)
}

// WriteText は、レポートを読みやすい文字で書く。
func WriteText(w io.Writer, r Report) error {
	var err error
	printf := func(format string, args ...any) {
		if err == nil {
			_, err = fmt.Fprintf(w, format, args...)
		}
	}
	printf("形式: %s\n", r.Layout)
	for _, f := range r.Fatal {
		printf("エラー（ファイル全体）: %s\n", issueText(f))
	}
	for _, a := range r.Accounts {
		printf("\n口座: %s\n", a.Label)
		if a.Skipped != "" {
			printf("  対象外: %s\n", a.Skipped)
		}
		for _, f := range a.Fatal {
			printf("  エラー（この口座は処理しません）: %s\n", issueText(f))
		}
		for _, i := range a.Issues {
			printf("  読めない行: %s\n", issueText(i))
		}
		if len(a.Entries) > 0 {
			tw := tabwriter.NewWriter(w, 0, 0, 2, ' ', 0)
			fmt.Fprintln(tw, "  行\t入金日\t金額\t振込人名\t扱い\t請求先\t補足")
			for _, e := range a.Entries {
				customer := ""
				if e.CustomerCode != "" {
					customer = e.CustomerCode + " " + e.CustomerName
				}
				detail := e.Detail
				if e.Fee > 0 {
					detail = fmt.Sprintf("手数料 %d円を差し引き", e.Fee)
				}
				if e.Tier != "" && e.Outcome == OutcomeRegister {
					detail = strings.TrimSpace(detail + " [" + e.Tier + "]")
				}
				if e.Result != "" {
					detail = strings.TrimSpace(detail + " → " + resultLabel[e.Result])
					if e.Error != "" {
						detail += "：" + e.Error
					}
				}
				fmt.Fprintf(tw, "  %d\t%s\t%d\t%s\t%s\t%s\t%s\n", e.Line, e.Date, e.Amount, e.Payer, label[e.Outcome], customer, detail)
			}
			if ferr := tw.Flush(); err == nil {
				err = ferr
			}
		}
		if a.OutgoingSkipped > 0 {
			printf("  出金 %d件は読み飛ばしました\n", a.OutgoingSkipped)
		}
	}
	counts := r.Counts()
	printf("\n集計: 登録（予定） %d件、未消込に預ける %d件、対象外 %d件、要確認 %d件\n",
		counts[OutcomeRegister], counts[OutcomeHold], counts[OutcomeIgnored], counts[OutcomeReview])
	if results := r.ResultCounts(); len(results) > 0 {
		printf("本体への結果: 登録 %d件、登録済み %d件、預けました %d件、預け済み %d件、失敗 %d件\n",
			results[ResultRegistered], results[ResultAlreadyRegistered], results[ResultDeposited], results[ResultAlreadyDeposited], results[ResultFailed])
	}
	return err
}

// issueText は、問題を1行の文字にする。
func issueText(i zengin.Issue) string {
	if i.Line == 0 {
		return i.Message
	}
	return fmt.Sprintf("%d行目: %s", i.Line, i.Message)
}
