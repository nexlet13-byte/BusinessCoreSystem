package report

import (
	"bytes"
	"encoding/json"
	"strings"
	"testing"

	"github.com/nexlet13-byte/BusinessCoreSystem/tools/bank-matcher/internal/matcher"
	"github.com/nexlet13-byte/BusinessCoreSystem/tools/bank-matcher/internal/zengin"
)

// build は、入金明細1口座分のファイルを読んで、レポートを作る。
func build(t *testing.T, fill func(b *zengin.Builder)) Report {
	t.Helper()
	b := zengin.NewBuilder(zengin.MUFG)
	b.Header("081223", "001", zengin.DepositOrdinary, "0001234567", "ｷｶﾝ")
	fill(b)
	b.Trailer().End()
	f, err := zengin.Parse(bytes.NewReader(b.Bytes(true)), zengin.MUFG)
	if err != nil {
		t.Fatal(err)
	}
	m := matcher.New([]matcher.Customer{
		{ID: 1, Code: "C1", Name: "みなと", NameKana: "ミナトショクヒン", Balance: 1100000},
		{ID: 2, Code: "C2", Name: "たいよう", NameKana: "タイヨウデンキ", Balance: 1000},
		{ID: 3, Code: "C3", Name: "たいよう販売", NameKana: "タイヨウデンキハンバイ", Balance: 1000},
	}, matcher.DefaultFees)
	return Build(f, m)
}

func TestBuildOutcomes(t *testing.T) {
	rep := build(t, func(b *zengin.Builder) {
		b.Data("22000001", "081222", "081222", true, "11", 1100000, "ｶ)ﾐﾅﾄｼﾖｸﾋﾝ") // 登録
		b.Data("22000002", "081222", "081222", true, "11", 990, "ﾀｲﾖｳﾃﾞﾝｷﾊﾝ")     // 複数の請求先
		b.Data("22000003", "081222", "081222", true, "12", 5000, "ﾎｶ")            // 他店券（対象外）
		b.Data("22000004", "081222", "081222", false, "11", 3000, "ﾎｶ")           // 出金（読み飛ばし）
	})
	if len(rep.Accounts) != 1 {
		t.Fatalf("口座数 %d", len(rep.Accounts))
	}
	a := rep.Accounts[0]
	want := []Outcome{OutcomeRegister, OutcomeHold, OutcomeIgnored}
	if len(a.Entries) != len(want) || a.OutgoingSkipped != 1 {
		t.Fatalf("entries=%d outgoing=%d", len(a.Entries), a.OutgoingSkipped)
	}
	for i, o := range want {
		if a.Entries[i].Outcome != o {
			t.Errorf("%d 件目の扱い = %s, want %s（%+v）", i+1, a.Entries[i].Outcome, o, a.Entries[i])
		}
	}
	if a.Entries[0].CustomerCode != "C1" || a.Entries[0].Date != "2026-12-22" {
		t.Errorf("登録: %+v", a.Entries[0])
	}
	if !strings.Contains(a.Entries[1].Detail, "C2") || !strings.Contains(a.Entries[1].Detail, "C3") {
		t.Errorf("複数の請求先の候補が出ていない: %q", a.Entries[1].Detail)
	}
	if rep.ExitCode() != 0 {
		t.Errorf("終了コード = %d", rep.ExitCode())
	}
	counts := rep.Counts()
	if counts[OutcomeRegister] != 1 || counts[OutcomeHold] != 1 || counts[OutcomeIgnored] != 1 {
		t.Errorf("集計: %v", counts)
	}
}

// 同じ請求先への入金が、口座をまたいで複数あれば、すべて預ける。
func TestDuplicateCustomerHeldAcrossAccounts(t *testing.T) {
	b := zengin.NewBuilder(zengin.MUFG)
	b.Header("081223", "001", zengin.DepositOrdinary, "0001234567", "ｷｶﾝ")
	b.Data("22000001", "081222", "081222", true, "11", 1100000, "ｶ)ﾐﾅﾄｼﾖｸﾋﾝ")
	b.Data("22000002", "081222", "081222", true, "11", 1000, "ﾀｲﾖｳﾃﾞﾝｷ")
	b.Trailer()
	b.Header("081223", "002", zengin.DepositCurrent, "0007654321", "ｷｶﾝ")
	b.Data("22000001", "081222", "081222", true, "11", 1100000, "ﾐﾅﾄｼﾖｸﾋﾝ(ｶ")
	b.Trailer().End()
	f, err := zengin.Parse(bytes.NewReader(b.Bytes(true)), zengin.MUFG)
	if err != nil {
		t.Fatal(err)
	}
	m := matcher.New([]matcher.Customer{
		{ID: 1, Code: "C1", NameKana: "ミナトショクヒン", Balance: 1100000},
		{ID: 2, Code: "C2", NameKana: "タイヨウデンキ", Balance: 1000},
	}, matcher.DefaultFees)
	rep := Build(f, m)
	first, second, other := rep.Accounts[0].Entries[0], rep.Accounts[1].Entries[0], rep.Accounts[0].Entries[1]
	if first.Outcome != OutcomeHold || second.Outcome != OutcomeHold || !strings.Contains(first.Detail, "2件") {
		t.Errorf("同じ請求先への2件が預けられていない: %+v / %+v", first, second)
	}
	if other.Outcome != OutcomeRegister {
		t.Errorf("別の請求先の入金は登録のまま: %+v", other)
	}
}

// 口座に銀行の訂正があれば、その口座の登録（予定）はすべて預ける。ほかの口座は変えない。
func TestCorrectionHoldsRegistersOfThatAccount(t *testing.T) {
	b := zengin.NewBuilder(zengin.MUFG)
	b.Header("081223", "001", zengin.DepositOrdinary, "0001234567", "ｷｶﾝ")
	b.Data("22000001", "081222", "081222", true, "11", 1100000, "ｶ)ﾐﾅﾄｼﾖｸﾋﾝ")
	b.Data("22000002", "081222", "081222", false, "19", 5000, "ｶ)ﾎｶ")
	b.Trailer()
	b.Header("081223", "002", zengin.DepositCurrent, "0007654321", "ｷｶﾝ")
	b.Data("22000001", "081222", "081222", true, "11", 1000, "ﾀｲﾖｳﾃﾞﾝｷ")
	b.Trailer().End()
	f, err := zengin.Parse(bytes.NewReader(b.Bytes(true)), zengin.MUFG)
	if err != nil {
		t.Fatal(err)
	}
	m := matcher.New([]matcher.Customer{
		{ID: 1, Code: "C1", NameKana: "ミナトショクヒン", Balance: 1100000},
		{ID: 2, Code: "C2", NameKana: "タイヨウデンキ", Balance: 1000},
	}, matcher.DefaultFees)
	rep := Build(f, m)
	if got := rep.Accounts[0].Entries[0]; got.Outcome != OutcomeHold || !strings.Contains(got.Detail, "訂正") {
		t.Errorf("訂正のある口座の入金: %+v", got)
	}
	if got := rep.Accounts[1].Entries[0]; got.Outcome != OutcomeRegister {
		t.Errorf("訂正のない口座の入金: %+v", got)
	}
	if rep.ExitCode() != 1 {
		t.Errorf("訂正があるときの終了コード = %d", rep.ExitCode())
	}
}

// ファイル全体が処理できないときは、どの口座の明細も判定しない。
func TestFileFatalJudgesNothing(t *testing.T) {
	b := zengin.NewBuilder(zengin.MUFG)
	b.Header("081223", "001", zengin.DepositOrdinary, "0001234567", "ｷｶﾝ")
	b.Data("22000001", "081222", "081222", true, "11", 1100000, "ｶ)ﾐﾅﾄｼﾖｸﾋﾝ")
	b.Trailer().End()
	data := append(b.Bytes(true), b.Records()[1]...) // エンドのあとにレコードを足す
	f, err := zengin.Parse(bytes.NewReader(data), zengin.MUFG)
	if err != nil {
		t.Fatal(err)
	}
	rep := Build(f, matcher.New([]matcher.Customer{{ID: 1, Code: "C1", NameKana: "ミナトショクヒン", Balance: 1100000}}, nil))
	if len(rep.Fatal) == 0 || len(rep.Accounts[0].Entries) != 0 || rep.ExitCode() != 2 {
		t.Errorf("fatal=%v entries=%d exit=%d", rep.Fatal, len(rep.Accounts[0].Entries), rep.ExitCode())
	}
}

// 銀行の訂正は、入金の訂正（出金として届く）も出金の訂正（入金として届く）も、要確認になる。
func TestCorrectionIsReview(t *testing.T) {
	rep := build(t, func(b *zengin.Builder) {
		b.Data("22000001", "081222", "081222", false, "19", 4000, "ｶ)ﾐﾅﾄｼﾖｸﾋﾝ") // 入金の訂正
		b.Data("22000002", "081222", "081222", true, "19", 4000, "ｶ)ﾐﾅﾄｼﾖｸﾋﾝ")  // 出金の訂正
	})
	entries := rep.Accounts[0].Entries
	if len(entries) != 2 || entries[0].Outcome != OutcomeReview || entries[1].Outcome != OutcomeReview {
		t.Fatalf("%+v", entries)
	}
	if !strings.Contains(entries[0].Detail, "入金の訂正") || !strings.Contains(entries[1].Detail, "出金の訂正") {
		t.Errorf("訂正の説明: %q / %q", entries[0].Detail, entries[1].Detail)
	}
	if rep.Counts()[OutcomeReview] != 2 {
		t.Errorf("集計: %v", rep.Counts())
	}
}

func TestExitCode(t *testing.T) {
	if got := (Report{Fatal: []zengin.Issue{{Message: "x"}}}).ExitCode(); got != 2 {
		t.Errorf("ファイル全体の問題 = %d", got)
	}
	if got := (Report{Accounts: []AccountReport{{Fatal: []zengin.Issue{{Message: "x"}}}}}).ExitCode(); got != 1 {
		t.Errorf("口座の問題 = %d", got)
	}
	if got := (Report{Accounts: []AccountReport{{Issues: []zengin.Issue{{Line: 3, Message: "x"}}}}}).ExitCode(); got != 1 {
		t.Errorf("読めない行 = %d", got)
	}
	if got := (Report{Accounts: []AccountReport{{Entries: []Entry{{Outcome: OutcomeReview}}}}}).ExitCode(); got != 1 {
		t.Errorf("要確認 = %d", got)
	}
	if got := (Report{Accounts: []AccountReport{{Entries: []Entry{{Outcome: OutcomeHold}}}}}).ExitCode(); got != 0 {
		t.Errorf("預けるだけ = %d", got)
	}
	if got := (Report{Accounts: []AccountReport{{Skipped: "対象外"}}}).ExitCode(); got != 0 {
		t.Errorf("対象外の口座だけ = %d", got)
	}
}

func TestWriteTextAndJSON(t *testing.T) {
	rep := build(t, func(b *zengin.Builder) {
		b.Data("22000001", "081222", "081222", true, "11", 1100000, "ｶ)ﾐﾅﾄｼﾖｸﾋﾝ")
	})
	var text bytes.Buffer
	if err := WriteText(&text, rep); err != nil {
		t.Fatal(err)
	}
	for _, want := range []string{"支店001 普通 1234567", "登録（予定）", "C1 みなと", "集計: 登録（予定） 1件"} {
		if !strings.Contains(text.String(), want) {
			t.Errorf("文字のレポートに %q がない:\n%s", want, text.String())
		}
	}
	var js bytes.Buffer
	if err := WriteJSON(&js, rep); err != nil {
		t.Fatal(err)
	}
	var back Report
	if err := json.Unmarshal(js.Bytes(), &back); err != nil {
		t.Fatal(err)
	}
	if back.Accounts[0].Entries[0].Outcome != OutcomeRegister || back.Accounts[0].Entries[0].InquiryNumber != "22000001" {
		t.Errorf("JSON: %+v", back.Accounts[0].Entries[0])
	}
}

// 処理しない口座の明細は、レポートに出ない。
func TestUnprocessableAccountHasNoEntries(t *testing.T) {
	b := zengin.NewBuilder(zengin.MUFG)
	b.Header("081223", "001", zengin.DepositOrdinary, "0001234567", "ｷｶﾝ")
	b.Data("22000001", "081222", "081222", true, "11", 100, "ｱｲｳｴｵｶｷ")
	b.Trailer().End()
	rec := b.Records()
	copy(rec[2][zengin.MUFG.TrailerInSum.Start-1:], "0000000000999") // 入金額合計を違う値にする
	f, err := zengin.Parse(bytes.NewReader(bytes.Join(rec, nil)), zengin.MUFG)
	if err != nil {
		t.Fatal(err)
	}
	rep := Build(f, matcher.New(nil, nil))
	if len(rep.Accounts[0].Entries) != 0 || len(rep.Accounts[0].Fatal) == 0 || rep.ExitCode() != 1 {
		t.Errorf("%+v exit=%d", rep.Accounts[0], rep.ExitCode())
	}
}
