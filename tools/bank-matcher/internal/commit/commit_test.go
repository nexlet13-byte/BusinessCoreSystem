package commit

import (
	"bytes"
	"context"
	"errors"
	"strings"
	"testing"
	"time"

	"github.com/nexlet13-byte/BusinessCoreSystem/tools/bank-matcher/internal/client"
	"github.com/nexlet13-byte/BusinessCoreSystem/tools/bank-matcher/internal/matcher"
	"github.com/nexlet13-byte/BusinessCoreSystem/tools/bank-matcher/internal/normalize"
	"github.com/nexlet13-byte/BusinessCoreSystem/tools/bank-matcher/internal/report"
	"github.com/nexlet13-byte/BusinessCoreSystem/tools/bank-matcher/internal/submission"
	"github.com/nexlet13-byte/BusinessCoreSystem/tools/bank-matcher/internal/zengin"
)

// fakeAPI は、送られた内容を記録する擬似の本体。fail に、送信番号ごとに返すエラーを入れる。
type fakeAPI struct {
	registered []client.ReceiptRequest
	deposited  []client.DepositRequest
	fail       map[string]error
	already    map[string]bool
	// registeredTokens は、入金として登録済みの送信番号（預けると「登録済み」と返す）。
	registeredTokens map[string]bool
}

func (f *fakeAPI) Register(_ context.Context, req client.ReceiptRequest) (client.Registration, error) {
	if err := f.fail[req.SubmissionToken]; err != nil {
		return client.Registration{}, err
	}
	f.registered = append(f.registered, req)
	return client.Registration{ID: len(f.registered), ReceiptNumber: "R-1", AlreadyRegistered: f.already[req.SubmissionToken]}, nil
}

func (f *fakeAPI) Deposit(_ context.Context, req client.DepositRequest) (client.Deposit, error) {
	if err := f.fail[req.SubmissionToken]; err != nil {
		return client.Deposit{}, err
	}
	if f.registeredTokens[req.SubmissionToken] {
		return client.Deposit{AlreadyRegistered: true, ReceiptNumber: "R-9"}, nil
	}
	f.deposited = append(f.deposited, req)
	return client.Deposit{ID: len(f.deposited), AlreadyDeposited: f.already[req.SubmissionToken]}, nil
}

var customers = []matcher.Customer{
	{ID: 1, Code: "C1", Name: "みなと", NameKana: "ミナトショクヒン", Balance: 1100000},
	{ID: 2, Code: "C2", Name: "さくら", NameKana: "サクラブッサン", Balance: 550000},
	{ID: 3, Code: "C3", Name: "あおぞら", NameKana: "アオゾラショウジ", Balance: 330000},
}

var accounts = []client.BankAccount{
	{ID: 11, BankCode: "0005", BranchCode: "001", DepositType: 1, AccountNumber: "1234567"},
	{ID: 12, BankCode: "0009", BranchCode: "002", DepositType: 1, AccountNumber: "7654321"}, // 別の銀行
}

var cats = Categories{Transfer: 100, Fee: 200}

// parse は、口座1つ分の入金明細を読む。
func parse(t *testing.T, branch, number string, fill func(b *zengin.Builder)) *zengin.File {
	t.Helper()
	b := zengin.NewBuilder(zengin.MUFG)
	b.Header("081223", branch, zengin.DepositOrdinary, number, "ｷｶﾝ")
	fill(b)
	b.Trailer().End()
	f, err := zengin.Parse(bytes.NewReader(b.Bytes(true)), zengin.MUFG)
	if err != nil {
		t.Fatal(err)
	}
	return f
}

// build は、口座を引き当ててレポートを作る。
func build(t *testing.T, f *zengin.File) report.Report {
	t.Helper()
	return report.BuildWith(f, matcher.New(customers, matcher.DefaultFees), MatchAccounts(f, "0005", accounts))
}

func statement(t *testing.T) report.Report {
	return build(t, parse(t, "001", "0001234567", func(b *zengin.Builder) {
		b.Data("22000001", "081222", "081222", true, "11", 1100000, "ｶ)ﾐﾅﾄｼﾖｸﾋﾝ") // 登録
		b.Data("22000002", "081222", "081222", true, "11", 549890, "ｻｸﾗﾌﾞﾂｻﾝ(ｶ")  // 手数料110円を差し引いた登録
		b.Data("22000003", "081222", "081222", true, "11", 300000, "ｱｵｿﾞﾗｼﾖｳｼﾞ")  // 入金残より少ない（候補つきで預ける）
		b.Data("22000004", "081222", "081222", true, "11", 100000, "ﾔﾏﾀﾞｺｳｷﾞﾖｳ")  // 請求先なし（候補なしで預ける）
		b.Data("22000005", "081222", "081222", true, "10", 50000, "")             // 現金（対象外）
	}))
}

// 登録は振込の明細に口座と金額、手数料を差し引いた入金は手数料の明細を足し、預けは候補と理由と正規化した名前を付ける。
func TestRunRegistersAndDeposits(t *testing.T) {
	rep := statement(t)
	api := &fakeAPI{}

	Run(context.Background(), api, &rep, cats, "meisai.txt")

	if len(api.registered) != 2 || len(api.deposited) != 2 {
		t.Fatalf("登録 %d 件、預け %d 件", len(api.registered), len(api.deposited))
	}
	r1 := api.registered[0]
	if r1.CustomerID != 1 || r1.ReceiptDate != "2026-12-22" || len(r1.Lines) != 1 ||
		r1.Lines[0].LineCategoryID != 100 || r1.Lines[0].Amount != 1100000 || *r1.Lines[0].BankAccountID != 11 {
		t.Errorf("登録1: %+v", r1)
	}
	if !strings.HasPrefix(r1.Note, "入金消込：") || len(r1.SubmissionToken) != 36 {
		t.Errorf("備考または送信番号: %+v", r1)
	}
	r2 := api.registered[1]
	if len(r2.Lines) != 2 || r2.Lines[0].Amount != 549890 || r2.Lines[1].LineCategoryID != 200 || r2.Lines[1].Amount != 110 || r2.Lines[1].BankAccountID != nil {
		t.Errorf("手数料つきの登録: %+v", r2)
	}
	d1, d2 := api.deposited[0], api.deposited[1]
	if d1.CandidateCustomerID == nil || *d1.CandidateCustomerID != 3 || !strings.Contains(d1.Reason, "入金残より少ない") ||
		d1.Amount != 300000 || d1.LineNo == 0 || *d1.BankAccountID != 11 || d1.NormalizedName == "" || !strings.HasPrefix(d1.Source, "meisai.txt ") {
		t.Errorf("預け1: %+v", d1)
	}
	if d1.PayerName != "ｱｵｿﾞﾗｼﾖｳｼﾞ" || d1.NormalizedName != normalize.Kana("ｱｵｿﾞﾗｼﾖｳｼﾞ") || d1.NormalizedName == d1.PayerName {
		t.Errorf("振込人名と正規化した名前: %q / %q", d1.PayerName, d1.NormalizedName)
	}
	if d2.CandidateCustomerID != nil {
		t.Errorf("請求先がないのに候補が付いています: %+v", d2)
	}
	counts := rep.ResultCounts()
	if counts[report.ResultRegistered] != 2 || counts[report.ResultDeposited] != 2 || rep.ExitCode() != 0 {
		t.Errorf("結果 %v 終了コード %d", counts, rep.ExitCode())
	}
	if rep.Accounts[0].Entries[0].ReceiptNumber != "R-1" {
		t.Errorf("入金番号が結果にありません")
	}
}

// 対象外と要確認の行は、何も送らない。
func TestRunSendsNothingForIgnoredAndReview(t *testing.T) {
	rep := build(t, parse(t, "001", "0001234567", func(b *zengin.Builder) {
		b.Data("22000001", "081222", "081222", true, "10", 50000, "")       // 現金
		b.Data("22000002", "081222", "081222", false, "19", 100000, "ｶ)ﾎｶ") // 訂正
	}))
	api := &fakeAPI{}

	Run(context.Background(), api, &rep, cats, "f")

	if len(api.registered)+len(api.deposited) != 0 || len(rep.ResultCounts()) != 0 {
		t.Errorf("送りました: %+v %+v", api.registered, api.deposited)
	}
	if rep.ExitCode() != 1 { // 訂正は要確認
		t.Errorf("終了コード %d", rep.ExitCode())
	}
}

// 同じ送信番号が登録済み・預け済みなら、その結果にして、失敗にはしない（流し直し）。
func TestRunReportsAlreadyRegisteredAndDeposited(t *testing.T) {
	rep := statement(t)
	api := &fakeAPI{already: map[string]bool{}}
	for _, e := range rep.Accounts[0].Entries {
		api.already[e.SubmissionToken] = true
	}

	Run(context.Background(), api, &rep, cats, "f")

	counts := rep.ResultCounts()
	if counts[report.ResultAlreadyRegistered] != 2 || counts[report.ResultAlreadyDeposited] != 2 || rep.ExitCode() != 0 {
		t.Errorf("結果 %v 終了コード %d", counts, rep.ExitCode())
	}
}

// 1件の失敗では止めず、次に進む。失敗は結果に残り、終了コードが 1 になる。
func TestRunContinuesAfterFailure(t *testing.T) {
	rep := statement(t)
	first := rep.Accounts[0].Entries[0].SubmissionToken
	api := &fakeAPI{fail: map[string]error{first: &client.APIError{Status: 400, Title: "入金を登録できません。", Detail: "入金日が正しくありません"}}}

	Run(context.Background(), api, &rep, cats, "f")

	e := rep.Accounts[0].Entries[0]
	if e.Result != report.ResultFailed || !strings.Contains(e.Error, "入金日が正しくありません") {
		t.Errorf("失敗が結果にありません: %+v", e)
	}
	if len(api.registered) != 1 || len(api.deposited) != 2 {
		t.Errorf("続きを処理していません: 登録 %d 件、預け %d 件", len(api.registered), len(api.deposited))
	}
	if rep.ExitCode() != 1 {
		t.Errorf("終了コード %d", rep.ExitCode())
	}
}

// 認証・権限のエラーは、そこで止めて、残りは処理しない（全部失敗するので）。
func TestRunStopsOnAuthError(t *testing.T) {
	rep := statement(t)
	first := rep.Accounts[0].Entries[0].SubmissionToken
	api := &fakeAPI{fail: map[string]error{first: &client.APIError{Status: 403, Title: "権限がありません"}}}

	stopped := Run(context.Background(), api, &rep, cats, "f")

	if !stopped {
		t.Error("止めたことが、戻り値で分かりません")
	}
	if len(api.registered)+len(api.deposited) != 0 {
		t.Errorf("止まっていません: 登録 %d 件、預け %d 件", len(api.registered), len(api.deposited))
	}
	failed := 0
	for _, e := range rep.Accounts[0].Entries {
		if e.Result == report.ResultFailed {
			failed++
			if e.Error == "" {
				t.Errorf("失敗の理由がありません: %+v", e)
			}
		}
	}
	if failed != 4 || rep.ExitCode() != 1 {
		t.Errorf("失敗 %d 件、終了コード %d（登録・預けの4件が失敗のはず）", failed, rep.ExitCode())
	}
}

// 手数料の区分がなければ、手数料を差し引いた入金だけが失敗する。
func TestRunFailsFeeEntryWithoutFeeCategory(t *testing.T) {
	rep := statement(t)
	api := &fakeAPI{}

	Run(context.Background(), api, &rep, Categories{Transfer: 100}, "f")

	if len(api.registered) != 1 || rep.Accounts[0].Entries[1].Result != report.ResultFailed || !strings.Contains(rep.Accounts[0].Entries[1].Error, "手数料の区分") {
		t.Errorf("登録 %d 件、%+v", len(api.registered), rep.Accounts[0].Entries[1])
	}
}

// 本体の口座に登録がない口座は、処理しない口座として報告し、何も送らない。
func TestUnmatchedAccountIsNotProcessed(t *testing.T) {
	rep := build(t, parse(t, "009", "0000000001", func(b *zengin.Builder) {
		b.Data("22000001", "081222", "081222", true, "11", 1100000, "ｶ)ﾐﾅﾄｼﾖｸﾋﾝ")
	}))
	api := &fakeAPI{}

	Run(context.Background(), api, &rep, cats, "f")

	a := rep.Accounts[0]
	if len(a.Entries) != 0 || len(a.Fatal) != 1 || len(api.registered) != 0 || rep.ExitCode() != 1 {
		t.Errorf("entries=%d fatal=%v 終了コード %d", len(a.Entries), a.Fatal, rep.ExitCode())
	}
}

// 口座の引き当ては、銀行コード・支店・預金種目・口座番号（前の 0 は無視）で決める。
func TestMatchAccounts(t *testing.T) {
	f := parse(t, "001", "0001234567", func(b *zengin.Builder) {})
	if got := MatchAccounts(f, "0005", accounts)[f.Accounts[0]]; got != 11 {
		t.Errorf("引き当て = %d", got)
	}
	if _, ok := MatchAccounts(f, "0009", accounts)[f.Accounts[0]]; ok {
		t.Error("別の銀行の口座に引き当てました")
	}
	other := []client.BankAccount{{ID: 5, BankCode: "0005", BranchCode: "001", DepositType: 2, AccountNumber: "1234567"}}
	if _, ok := MatchAccounts(f, "0005", other)[f.Accounts[0]]; ok {
		t.Error("預金種目が違う口座に引き当てました")
	}
}

func TestFindCategories(t *testing.T) {
	got, err := FindCategories([]client.Category{
		{ID: 1, Behavior: 11}, {ID: 2, Behavior: client.BehaviorBankTransfer}, {ID: 3, Behavior: client.BehaviorBankFee},
		{ID: 4, Behavior: client.BehaviorBankTransfer}, {ID: 5, Behavior: client.BehaviorBankFee},
	})
	if err != nil || got.Transfer != 2 || got.Fee != 3 {
		t.Errorf("got %+v, err %v", got, err)
	}
	if _, err := FindCategories([]client.Category{{ID: 3, Behavior: client.BehaviorBankFee}}); err == nil {
		t.Error("振込の区分がないのにエラーになりません")
	}
	if got, err := FindCategories([]client.Category{{ID: 2, Behavior: client.BehaviorBankTransfer}}); err != nil || got.Fee != 0 {
		t.Errorf("手数料の区分はなくてもよい: %+v %v", got, err)
	}
}

func TestTruncateKeepsWithinLimit(t *testing.T) {
	if got := truncate(strings.Repeat("あ", 300), 200); len([]rune(got)) != 200 {
		t.Errorf("長さ %d", len([]rune(got)))
	}
	if truncate("  短い  ", 200) != "短い" {
		t.Error("前後の空白を除いていません")
	}
}

// 流し直しで、入金残が減って「預ける」判定になった明細は、同じ送信番号の入金が登録済みなら、失敗にせず「登録済み」にする。
func TestRunDepositOfAlreadyRegisteredReceiptIsNotAFailure(t *testing.T) {
	rep := statement(t)
	api := &fakeAPI{registeredTokens: map[string]bool{}}
	for _, e := range rep.Accounts[0].Entries {
		if e.Outcome == report.OutcomeHold {
			api.registeredTokens[e.SubmissionToken] = true
		}
	}

	Run(context.Background(), api, &rep, cats, "f")

	counts := rep.ResultCounts()
	if counts[report.ResultAlreadyRegistered] != 2 || counts[report.ResultFailed] != 0 || len(api.deposited) != 0 || rep.ExitCode() != 0 {
		t.Errorf("結果 %v、預け %d 件、終了コード %d", counts, len(api.deposited), rep.ExitCode())
	}
	if e := rep.Accounts[0].Entries[2]; e.ReceiptNumber != "R-9" {
		t.Errorf("登録済みの入金番号がありません: %+v", e)
	}
}

// キャンセル（Ctrl+C）されたら、何も送らず、残りを「中断しました」にする。
func TestRunStopsWhenCancelled(t *testing.T) {
	rep := statement(t)
	api := &fakeAPI{}
	ctx, cancel := context.WithCancel(context.Background())
	cancel()

	stopped := Run(ctx, api, &rep, cats, "f")

	if !stopped || len(api.registered)+len(api.deposited) != 0 || rep.ResultCounts()[report.ResultFailed] != 4 ||
		rep.Accounts[0].Entries[0].Error != "中断しました" || rep.ExitCode() != 1 {
		t.Errorf("stopped=%v 結果 %v", stopped, rep.ResultCounts())
	}
}

// 振込依頼人名が空・法人格の略語だけで、正規化すると空になっても、本体の必須の項目を空にしない。
func TestDepositFillsEmptyNormalizedAndPayerName(t *testing.T) {
	rep := build(t, parse(t, "001", "0001234567", func(b *zengin.Builder) {
		b.Data("22000001", "081222", "081222", true, "11", 100000, "")
		b.Data("22000002", "081222", "081222", true, "11", 100000, "ｶ)")
	}))
	api := &fakeAPI{}

	Run(context.Background(), api, &rep, cats, "f")

	if len(api.deposited) != 2 {
		t.Fatalf("預け %d 件", len(api.deposited))
	}
	for _, d := range api.deposited {
		if strings.TrimSpace(d.PayerName) == "" || strings.TrimSpace(d.NormalizedName) == "" {
			t.Errorf("空の項目があります: %+v", d)
		}
	}
	if api.deposited[1].NormalizedName != "ｶ)" {
		t.Errorf("正規化すると空になる名前は、振込人名を使う: %q", api.deposited[1].NormalizedName)
	}
}

// 送信番号は、銀行コード・口座・勘定日・照会番号から決まる（定義の表示名には依存しない）。
func TestEntrySubmissionTokenComesFromBankCodeAccountAndInquiry(t *testing.T) {
	rep := statement(t)

	want := submission.Token("0005",
		zengin.Header{BranchCode: "001", DepositType: zengin.DepositOrdinary, AccountNumber: "0001234567"},
		zengin.Deposit{InquiryNumber: "22000001", AccountingDate: time.Date(2026, 12, 22, 0, 0, 0, 0, time.UTC)})

	if got := rep.Accounts[0].Entries[0].SubmissionToken; got != want {
		t.Errorf("送信番号 %s、想定 %s", got, want)
	}
}

// outageAPI は、登録・預けの呼び出しの数を数え、指定した順番（0 から）の呼び出しだけ失敗させる擬似の本体。
type outageAPI struct {
	fakeAPI
	// calls は、これまでの呼び出しの数。
	calls int
	// errs は、呼び出しの順番ごとに返すエラー（なければ成功）。
	errs map[int]error
	// onCall は、呼び出しのたびに実行する処理（nil でもよい）。
	onCall func(n int)
}

// next は、次の呼び出しのエラーを返す。
func (o *outageAPI) next() error {
	n := o.calls
	o.calls++
	if o.onCall != nil {
		o.onCall(n)
	}
	return o.errs[n]
}

func (o *outageAPI) Register(ctx context.Context, req client.ReceiptRequest) (client.Registration, error) {
	if err := o.next(); err != nil {
		return client.Registration{}, err
	}
	return o.fakeAPI.Register(ctx, req)
}

func (o *outageAPI) Deposit(ctx context.Context, req client.DepositRequest) (client.Deposit, error) {
	if err := o.next(); err != nil {
		return client.Deposit{}, err
	}
	return o.fakeAPI.Deposit(ctx, req)
}

// down は、本体が使えない状態のエラー。
func down() error {
	return &client.ConnectionError{Message: "本体に接続できません", Err: errors.New("refused")}
}

// results は、処理する4件（登録2・預け2）の結果を順に返す。
func results(rep report.Report) []report.Result {
	var list []report.Result
	for _, e := range rep.Accounts[0].Entries {
		if e.Outcome == report.OutcomeRegister || e.Outcome == report.OutcomeHold {
			list = append(list, e.Result)
		}
	}
	return list
}

// 本体が使えない状態が既定の件数（3）続いたら止めて、残りは呼ばずに「処理していません」の失敗にする。
func TestRunStopsAfterConsecutiveOutage(t *testing.T) {
	rep := statement(t)
	api := &outageAPI{errs: map[int]error{0: down(), 1: &client.APIError{Status: 503}, 2: down()}}

	stopped := Run(context.Background(), api, &rep, cats, "f")

	if !stopped || api.calls != 3 {
		t.Fatalf("stopped=%v, 呼び出し %d 回（3回で止まるはず）", stopped, api.calls)
	}
	last := rep.Accounts[0].Entries[3]
	if last.Result != report.ResultFailed || !strings.Contains(last.Error, "3 件続いた") || !strings.Contains(last.Error, "処理していません") {
		t.Errorf("残りの明細: %+v", last)
	}
}

// 続いていなければ止めない（成功が挟まれば、数え直す）。
func TestRunDoesNotStopWhenOutageIsNotConsecutive(t *testing.T) {
	rep := statement(t)
	api := &outageAPI{errs: map[int]error{0: down(), 2: down()}}

	stopped := RunWith(context.Background(), api, &rep, cats, "f", 2)

	got := results(rep)
	if stopped || api.calls != 4 || got[0] != report.ResultFailed || got[1] != report.ResultRegistered || got[2] != report.ResultFailed || got[3] != report.ResultDeposited {
		t.Errorf("stopped=%v, 呼び出し %d 回, 結果 %v", stopped, api.calls, got)
	}
}

// 本体が応答した失敗（入力の誤りなど）は、続いた数を数え直す。
func TestRunAnsweredErrorResetsOutageCount(t *testing.T) {
	rep := statement(t)
	api := &outageAPI{errs: map[int]error{0: down(), 1: &client.APIError{Status: 400, Title: "入力の誤り"}, 2: down()}}

	stopped := RunWith(context.Background(), api, &rep, cats, "f", 2)

	if stopped || api.calls != 4 {
		t.Errorf("stopped=%v, 呼び出し %d 回（400 が挟まるので止まらないはず）", stopped, api.calls)
	}
}

// 0 を指定すると、止めない。
func TestRunZeroMaxOutageNeverStops(t *testing.T) {
	rep := statement(t)
	api := &outageAPI{errs: map[int]error{0: down(), 1: down(), 2: down(), 3: down()}}

	stopped := RunWith(context.Background(), api, &rep, cats, "f", 0)

	if stopped || api.calls != 4 {
		t.Errorf("stopped=%v, 呼び出し %d 回", stopped, api.calls)
	}
}

// キャンセルされたあとの通信の失敗は、本体の停止とは数えない（残りは「中断しました」のまま）。
func TestRunCancelIsNotCountedAsOutage(t *testing.T) {
	rep := statement(t)
	ctx, cancel := context.WithCancel(context.Background())
	defer cancel()
	api := &outageAPI{errs: map[int]error{0: down()}, onCall: func(int) { cancel() }}

	stopped := RunWith(ctx, api, &rep, cats, "f", 1)

	if !stopped || rep.Accounts[0].Entries[1].Error != "中断しました" {
		t.Errorf("stopped=%v, 残りの明細: %+v", stopped, rep.Accounts[0].Entries[1])
	}
}
