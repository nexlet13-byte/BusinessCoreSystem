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
		b.Data("22000005", "081222", "081222", false, "19", 4000, "ｶ)ﾐﾅﾄｼﾖｸﾋﾝ")   // 入金の訂正
		b.Data("22000006", "081222", "081222", true, "19", 4000, "ｶ)ﾐﾅﾄｼﾖｸﾋﾝ")    // 出金の訂正
	})
	if len(rep.Accounts) != 1 {
		t.Fatalf("口座数 %d", len(rep.Accounts))
	}
	a := rep.Accounts[0]
	want := []Outcome{OutcomeRegister, OutcomeHold, OutcomeIgnored, OutcomeReview, OutcomeReview}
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
	if !strings.Contains(a.Entries[3].Detail, "入金の訂正") || !strings.Contains(a.Entries[4].Detail, "出金の訂正") {
		t.Errorf("訂正の説明: %q / %q", a.Entries[3].Detail, a.Entries[4].Detail)
	}
	if rep.ExitCode() != 0 {
		t.Errorf("終了コード = %d", rep.ExitCode())
	}
	counts := rep.Counts()
	if counts[OutcomeRegister] != 1 || counts[OutcomeHold] != 1 || counts[OutcomeIgnored] != 1 || counts[OutcomeReview] != 2 {
		t.Errorf("集計: %v", counts)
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
