// Package commit は、照合の結果（report.Report）を、本体の API で実行する。
//
// 自動で登録する入金（OutcomeRegister）は入金として登録し、迷う入金（OutcomeHold）は未消込の入金として預ける。
// 対象外（OutcomeIgnored）と要確認（OutcomeReview）は、何もしない。
// 送信番号は明細ごとに固定なので、同じファイルを流し直しても、途中で止まったあとにやり直しても、二重にならない。
package commit

import (
	"context"
	"errors"
	"fmt"
	"strings"
	"unicode/utf8"

	"github.com/nexlet13-byte/BusinessCoreSystem/tools/bank-matcher/internal/client"
	"github.com/nexlet13-byte/BusinessCoreSystem/tools/bank-matcher/internal/normalize"
	"github.com/nexlet13-byte/BusinessCoreSystem/tools/bank-matcher/internal/report"
	"github.com/nexlet13-byte/BusinessCoreSystem/tools/bank-matcher/internal/zengin"
)

// 本体の入力の長さの上限（文字数）。
const (
	maxNote   = 200
	maxReason = 200
	maxSource = 100
)

// DefaultMaxOutage は、本体が使えない（通信の失敗・一時的なエラー）状態が何件続いたら、処理を止めるかの既定値。
// 1件ごとの再試行で待つ（最大で、通信の待ち 30 秒×4 回＋再試行の待ち）ので、止めないと、件数に比例して何時間も待つことになる。
const DefaultMaxOutage = 3

// API は、登録と預けに使う本体の API。テストで差し替えられるよう、インターフェースにしている。
type API interface {
	// Register は、入金を登録する。
	Register(ctx context.Context, req client.ReceiptRequest) (client.Registration, error)
	// Deposit は、未消込の入金を預ける。
	Deposit(ctx context.Context, req client.DepositRequest) (client.Deposit, error)
}

// Categories は、入金の明細に使う区分の Id。
type Categories struct {
	// Transfer は、振込の区分。
	Transfer int
	// Fee は、手数料の区分（なければ 0。手数料を差し引いた入金は登録できず、失敗になる）。
	Fee int
}

// FindCategories は、区分の一覧から、振込と手数料の区分を選ぶ（扱いが同じものが複数あれば、先頭＝コードが小さいもの）。
// 振込の区分がなければ、入金を登録できないので、エラーにする。
func FindCategories(list []client.Category) (Categories, error) {
	var c Categories
	for _, item := range list {
		switch {
		case item.Behavior == client.BehaviorBankTransfer && c.Transfer == 0:
			c.Transfer = item.ID
		case item.Behavior == client.BehaviorBankFee && c.Fee == 0:
			c.Fee = item.ID
		}
	}
	if c.Transfer == 0 {
		return c, errors.New("本体に、有効な振込の区分（入金：振込）がありません")
	}
	return c, nil
}

// MatchAccounts は、ファイルの口座（支店コード・預金種目・口座番号）を、本体の自社の銀行口座に引き当てる。
// 引き当てられない口座は、結果に含めない。口座番号は、前の 0 を除いて比べる。
func MatchAccounts(file *zengin.File, bankCode string, accounts []client.BankAccount) map[*zengin.Account]int {
	result := map[*zengin.Account]int{}
	for _, acc := range file.Accounts {
		number := strings.TrimLeft(acc.Header.AccountNumber, "0")
		for _, a := range accounts {
			if a.BankCode == bankCode && a.BranchCode == acc.Header.BranchCode &&
				fmt.Sprint(a.DepositType) == string(acc.Header.DepositType) && strings.TrimLeft(a.AccountNumber, "0") == number {
				result[acc] = a.ID
				break
			}
		}
	}
	return result
}

// Run は、レポートの登録・預けを本体で実行し、結果（Result、ReceiptNumber、Error）をレポートに書き込む。
// 1件の失敗では止めず、次の明細に進む（流し直せば、済んだ明細は二重にならない）。
// 認証・権限のエラー（401・403）は、続けても全部失敗するので、そこで止めて、残りを「処理していません」の失敗にする。
// キャンセル（Ctrl+C）されたときも、そこで止めて、残りを「中断しました」の失敗にする。
// source は、預けた入金の取込元の識別（ファイル名など）。口座の表示名を付けて送る。
// 本体が使えない状態（通信の失敗、408・429・500・502・503・504）が DefaultMaxOutage 件続いたときも、そこで止める。
// 途中で止めたとき（認証・権限のエラー、本体が使えない、キャンセル）は true を返す。
func Run(ctx context.Context, api API, rep *report.Report, cats Categories, source string) (stopped bool) {
	return RunWith(ctx, api, rep, cats, source, DefaultMaxOutage)
}

// RunWith は、Run と同じ。本体が使えない状態が maxOutage 件続いたら止める（0 以下なら、止めない）。
// 本体が応答した件（成功、入力の誤り、送信番号の食い違いなど）があれば、続いた数は 0 に戻る。
// 止めたあとの明細は、「処理していません」の失敗にする（流し直せば、済んだ明細は二重にならない）。
func RunWith(ctx context.Context, api API, rep *report.Report, cats Categories, source string, maxOutage int) (stopped bool) {
	aborted := ""
	outage := 0 // 本体が使えない状態が、何件続いているか
	for ai := range rep.Accounts {
		acc := &rep.Accounts[ai]
		for ei := range acc.Entries {
			e := &acc.Entries[ei]
			if e.Outcome != report.OutcomeRegister && e.Outcome != report.OutcomeHold {
				continue
			}
			if aborted == "" && ctx.Err() != nil {
				aborted = "中断しました"
			}
			if aborted != "" {
				e.Result, e.Error = report.ResultFailed, aborted
				stopped = true
				continue
			}
			var err error
			switch e.Outcome {
			case report.OutcomeRegister:
				err = register(ctx, api, e, acc.BankAccountID, cats)
			default:
				err = deposit(ctx, api, e, acc, truncate(source+" "+acc.Label, maxSource))
			}
			if err == nil || !client.IsUnavailable(err) {
				outage = 0
			}
			if err != nil {
				e.Result, e.Error = report.ResultFailed, err.Error()
				if client.IsAuth(err) {
					aborted = "認証または権限のエラーのため、処理していません"
					stopped = true
				} else if client.IsUnavailable(err) && ctx.Err() == nil {
					outage++
					if maxOutage > 0 && outage >= maxOutage {
						aborted = fmt.Sprintf("本体が使えない状態が %d 件続いたため、処理していません（本体を確かめてから、同じファイルを流し直してください）", outage)
						stopped = true
					}
				}
			}
		}
	}
	return stopped
}

// register は、自動で登録する入金を、入金として登録する。振込手数料を差し引かれた入金は、手数料の明細を足す（合計が入金残と合う）。
func register(ctx context.Context, api API, e *report.Entry, bankAccountID int, cats Categories) error {
	account := bankAccountID
	lines := []client.ReceiptLine{{LineCategoryID: cats.Transfer, Amount: e.Amount, BankAccountID: &account}}
	if e.Fee > 0 {
		if cats.Fee == 0 {
			return errors.New("振込手数料を差し引いた入金ですが、本体に、有効な手数料の区分（入金：手数料）がありません")
		}
		lines = append(lines, client.ReceiptLine{LineCategoryID: cats.Fee, Amount: e.Fee})
	}
	out, err := api.Register(ctx, client.ReceiptRequest{
		SubmissionToken: e.SubmissionToken,
		CustomerID:      e.CustomerID,
		ReceiptDate:     e.Date,
		Note:            truncate("入金消込："+e.Payer, maxNote),
		Lines:           lines,
	})
	if err != nil {
		return err
	}
	e.ReceiptNumber = out.ReceiptNumber
	e.Result = report.ResultRegistered
	if out.AlreadyRegistered {
		e.Result = report.ResultAlreadyRegistered
	}
	return nil
}

// deposit は、迷う入金を、未消込の入金として預ける。候補の請求先があれば付ける。
func deposit(ctx context.Context, api API, e *report.Entry, acc *report.AccountReport, source string) error {
	// 本体は、正規化した名前を必須にしている。名前が法人格の略語だけなどで、正規化すると空になるときは、振込人名をそのまま使う。
	normalized := normalize.Kana(e.Payer)
	if normalized == "" {
		normalized = strings.TrimSpace(e.Payer)
	}
	if normalized == "" {
		normalized = emptyPayer
	}
	req := client.DepositRequest{
		SubmissionToken: e.SubmissionToken,
		Source:          source,
		LineNo:          e.Line,
		ReceiptDate:     e.Date,
		Amount:          e.Amount,
		PayerName:       payerOrPlaceholder(e.Payer),
		NormalizedName:  normalized,
		Reason:          truncate(e.Detail, maxReason),
	}
	if e.CustomerID != 0 {
		id := e.CustomerID
		req.CandidateCustomerID = &id
	}
	if acc.BankAccountID != 0 {
		id := acc.BankAccountID
		req.BankAccountID = &id
	}
	out, err := api.Deposit(ctx, req)
	if err != nil {
		return err
	}
	switch {
	case out.AlreadyRegistered:
		// 同じ送信番号の入金が登録済み（流し直しで、入金残が減って「迷う」判定になった明細）。預けていない。
		e.Result, e.ReceiptNumber = report.ResultAlreadyRegistered, out.ReceiptNumber
	case out.AlreadyDeposited:
		e.Result = report.ResultAlreadyDeposited
	default:
		e.Result = report.ResultDeposited
	}
	return nil
}

// emptyPayer は、振込依頼人名が空のときに、本体に送る代わりの文字（本体は、振込人名を必須にしている）。
const emptyPayer = "（振込依頼人名なし）"

// payerOrPlaceholder は、振込人名が空のときは、代わりの文字にする。
func payerOrPlaceholder(payer string) string {
	if strings.TrimSpace(payer) == "" {
		return emptyPayer
	}
	return payer
}

// truncate は、文字数の上限に切り詰める（本体の入力の長さの上限を超えないように）。
func truncate(s string, max int) string {
	s = strings.TrimSpace(s)
	if utf8.RuneCountInString(s) <= max {
		return s
	}
	return string([]rune(s)[:max])
}
