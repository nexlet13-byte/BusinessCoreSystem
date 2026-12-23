package zengin

import (
	"bytes"
	"errors"
	"strings"
	"testing"
)

// goodBuilder は、2口座・入金と出金を含む、正しいファイルの Builder。
func goodBuilder() *Builder {
	b := NewBuilder(MUFG)
	b.Header("081223", "001", DepositOrdinary, "0001234567", "ｷｶﾝ")
	b.Data("22000001", "081222", "081222", true, "11", 1100000, "ｶ)ﾐﾅﾄｼﾖｸﾋﾝ")
	b.Data("22000002", "081222", "081221", false, "11", 80000, "ｶ)ﾆﾎﾝ")
	b.Trailer()
	b.Header("081223", "002", DepositCurrent, "0007654321", "ｷｶﾝ")
	b.Data("22000001", "081222", "081222", true, "10", 5000, "")
	b.Trailer()
	b.End()
	return b
}

// parseRecords は、レコードをつないで読む（改行なし）。
func parseRecords(t *testing.T, records [][]byte) *File {
	t.Helper()
	f, err := Parse(bytes.NewReader(bytes.Join(records, nil)), MUFG)
	if err != nil {
		t.Fatalf("Parse: %v", err)
	}
	return f
}

func TestParseGoodFile(t *testing.T) {
	for _, crlf := range []bool{true, false} {
		f, err := Parse(bytes.NewReader(goodBuilder().Bytes(crlf)), MUFG)
		if err != nil {
			t.Fatalf("crlf=%v: %v", crlf, err)
		}
		if len(f.Fatal) != 0 || len(f.Accounts) != 2 {
			t.Fatalf("crlf=%v: fatal=%v accounts=%d", crlf, f.Fatal, len(f.Accounts))
		}
		a := f.Accounts[0]
		if !a.Processable() || len(a.Issues) != 0 || len(a.Deposits) != 2 {
			t.Fatalf("crlf=%v: %+v", crlf, a)
		}
		if a.Header.BranchCode != "001" || a.Header.DepositType != DepositOrdinary || a.Header.AccountNumber != "0001234567" {
			t.Errorf("ヘッダ: %+v", a.Header)
		}
		d := a.Deposits[0]
		if d.InquiryNumber != "22000001" || !d.Incoming || d.Kind != "11" || d.Amount != 1100000 || d.PayerName != "ｶ)ﾐﾅﾄｼﾖｸﾋﾝ" {
			t.Errorf("明細: %+v", d)
		}
		if got := d.TransactionDate.Format("2006-01-02"); got != "2026-12-22" {
			t.Errorf("預入・払出日 = %s", got)
		}
		if a.Deposits[1].Incoming || a.Deposits[1].TransactionDate.Format("2006-01-02") != "2026-12-21" {
			t.Errorf("出金: %+v", a.Deposits[1])
		}
		if f.Accounts[1].Header.DepositType != DepositCurrent {
			t.Errorf("2口座目: %+v", f.Accounts[1].Header)
		}
	}
}

// 定義の項目が、レコードの長さに収まっていること。
func TestLayoutFieldsFitRecord(t *testing.T) {
	l := MUFG
	fields := map[string]Field{
		"Kind": l.Kind, "HeaderType": l.HeaderType, "CodeKind": l.CodeKind, "CreatedOn": l.CreatedOn, "BranchCode": l.BranchCode,
		"BranchName": l.BranchName, "DepositType": l.DepositType, "AccountNumber": l.AccountNumber, "AccountName": l.AccountName,
		"InquiryNumber": l.InquiryNumber, "AccountingDate": l.AccountingDate, "TransactionDate": l.TransactionDate,
		"Direction": l.Direction, "TransactionKind": l.TransactionKind, "Amount": l.Amount, "PayerName": l.PayerName,
		"SourceBank": l.SourceBank, "SourceBranch": l.SourceBranch, "EDI": l.EDI, "TrailerInCount": l.TrailerInCount,
		"TrailerInSum": l.TrailerInSum, "TrailerOutCount": l.TrailerOutCount, "TrailerOutSum": l.TrailerOutSum,
		"TrailerDataCount": l.TrailerDataCount, "EndTotalCount": l.EndTotalCount, "EndAccountCount": l.EndAccountCount,
	}
	for name, f := range fields {
		if f.Start < 1 || f.Len < 1 || f.End() > l.RecordLength {
			t.Errorf("%s が範囲外: %+v", name, f)
		}
	}
}

// 項目の位置を、仕様書の項目の長さの並び（累計）から求めた値と照合する。
func TestLayoutMatchesSpecification(t *testing.T) {
	cumulative := func(lengths ...int) []int {
		starts := make([]int, len(lengths))
		pos := 1
		for i, n := range lengths {
			starts[i] = pos
			pos += n
		}
		if pos-1 != 200 {
			t.Fatalf("仕様書の長さの合計が200ではない: %d", pos-1)
		}
		return starts
	}
	data := cumulative(1, 8, 6, 6, 1, 2, 12, 12, 6, 6, 1, 7, 3, 10, 48, 15, 15, 3, 17, 20, 1)
	header := cumulative(1, 2, 1, 6, 6, 6, 4, 15, 3, 15, 3, 1, 10, 40, 1, 1, 14, 71)
	trailer := cumulative(1, 6, 13, 6, 13, 1, 14, 7, 139)
	end := cumulative(1, 10, 5, 184)
	checks := []struct {
		name string
		got  int
		want int
	}{
		{"照会番号", MUFG.InquiryNumber.Start, data[1]}, {"勘定日", MUFG.AccountingDate.Start, data[2]},
		{"預入・払出日", MUFG.TransactionDate.Start, data[3]}, {"入払区分", MUFG.Direction.Start, data[4]},
		{"取引区分", MUFG.TransactionKind.Start, data[5]}, {"取引金額", MUFG.Amount.Start, data[6]},
		{"振込依頼人名", MUFG.PayerName.Start, data[14]}, {"仕向銀行名", MUFG.SourceBank.Start, data[15]},
		{"仕向店名", MUFG.SourceBranch.Start, data[16]}, {"EDI情報", MUFG.EDI.Start, data[19]},
		{"作成日", MUFG.CreatedOn.Start, header[3]}, {"支店コード", MUFG.BranchCode.Start, header[8]},
		{"支店名", MUFG.BranchName.Start, header[9]}, {"預金種目", MUFG.DepositType.Start, header[11]},
		{"口座番号", MUFG.AccountNumber.Start, header[12]}, {"口座名", MUFG.AccountName.Start, header[13]},
		{"入金件数", MUFG.TrailerInCount.Start, trailer[1]}, {"入金額合計", MUFG.TrailerInSum.Start, trailer[2]},
		{"出金件数", MUFG.TrailerOutCount.Start, trailer[3]}, {"出金額合計", MUFG.TrailerOutSum.Start, trailer[4]},
		{"データレコード件数", MUFG.TrailerDataCount.Start, trailer[7]},
		{"レコード総件数", MUFG.EndTotalCount.Start, end[1]}, {"口座数", MUFG.EndAccountCount.Start, end[2]},
	}
	for _, c := range checks {
		if c.got != c.want {
			t.Errorf("%s の位置 = %d, 仕様書の累計 = %d", c.name, c.got, c.want)
		}
	}
}

// problem は、壊し方と、読んだ結果への期待。
type problem struct {
	name string
	// mutate は、goodBuilder のレコードを書き換える。
	mutate func(r [][]byte)
	// check は、読んだ結果を確かめる。
	check func(t *testing.T, f *File)
}

func hasIssue(issues []Issue, text string) bool {
	for _, i := range issues {
		if strings.Contains(i.Message, text) {
			return true
		}
	}
	return false
}

func TestParseProblems(t *testing.T) {
	// goodBuilder のレコードの並び: 0 ヘッダ, 1 入金, 2 出金, 3 トレーラ, 4 ヘッダ, 5 入金(現金), 6 トレーラ, 7 エンド。
	set := func(rec []byte, f Field, s string) { copy(rec[f.Start-1:f.Start-1+f.Len], s) }
	tests := []problem{
		{"EBCDIC のヘッダはその口座を処理しない", func(r [][]byte) { r[0][MUFG.CodeKind.Start-1] = '1' }, func(t *testing.T, f *File) {
			if f.Accounts[0].Processable() || !hasIssue(f.Accounts[0].Fatal, "EBCDIC") {
				t.Errorf("%+v", f.Accounts[0].Fatal)
			}
			if !f.Accounts[1].Processable() {
				t.Error("ほかの口座は処理できる")
			}
		}},
		{"種別コードが違うと口座を処理しない", func(r [][]byte) { set(r[0], MUFG.HeaderType, "04") }, func(t *testing.T, f *File) {
			if !hasIssue(f.Accounts[0].Fatal, "種別コード") {
				t.Errorf("%+v", f.Accounts[0].Fatal)
			}
		}},
		{"作成日が実在しないと口座を処理しない", func(r [][]byte) { set(r[0], MUFG.CreatedOn, "081340") }, func(t *testing.T, f *File) {
			if !hasIssue(f.Accounts[0].Fatal, "作成日") {
				t.Errorf("%+v", f.Accounts[0].Fatal)
			}
		}},
		{"金額が数字でない行があると、トレーラの照合ができないので口座を処理しない", func(r [][]byte) { set(r[1], MUFG.Amount, "00000011ABCD") }, func(t *testing.T, f *File) {
			a := f.Accounts[0]
			if a.Processable() || len(a.Issues) != 1 || a.Issues[0].Line != 2 || len(a.Deposits) != 1 || !hasIssue(a.Fatal, "照合ができません") {
				t.Errorf("issues=%v deposits=%d fatal=%v", a.Issues, len(a.Deposits), a.Fatal)
			}
			if !f.Accounts[1].Processable() {
				t.Error("ほかの口座は処理できる")
			}
		}},
		{"日付など金額以外が読めない行は読み飛ばし、ほかの行は読む（照合はできる）", func(r [][]byte) { set(r[1], MUFG.TransactionDate, "081332") }, func(t *testing.T, f *File) {
			a := f.Accounts[0]
			if !a.Processable() || len(a.Issues) != 1 || len(a.Deposits) != 1 {
				t.Errorf("issues=%v deposits=%d fatal=%v", a.Issues, len(a.Deposits), a.Fatal)
			}
		}},
		{"照会番号の先頭2桁が勘定日の日と違う行は読み飛ばす", func(r [][]byte) { set(r[1], MUFG.InquiryNumber, "21000001") }, func(t *testing.T, f *File) {
			if !hasIssue(f.Accounts[0].Issues, "先頭2桁") || len(f.Accounts[0].Deposits) != 1 {
				t.Errorf("%+v", f.Accounts[0].Issues)
			}
		}},
		{"同じ口座の中で照会番号が重複する行は読み飛ばす", func(r [][]byte) { set(r[2], MUFG.InquiryNumber, "22000001") }, func(t *testing.T, f *File) {
			if !hasIssue(f.Accounts[0].Issues, "重複") || len(f.Accounts[0].Deposits) != 1 {
				t.Errorf("%+v", f.Accounts[0].Issues)
			}
		}},
		{"EBCDIC の数字で始まるレコードは、文字コードの問題として報告する", func(r [][]byte) { r[0][0] = 0xF1 }, func(t *testing.T, f *File) {
			if !hasIssue(f.Fatal, "EBCDIC") {
				t.Errorf("%+v", f.Fatal)
			}
		}},
		{"出金件数がトレーラと違うと口座を処理しない", func(r [][]byte) { set(r[3], MUFG.TrailerOutCount, "000009") }, func(t *testing.T, f *File) {
			if !hasIssue(f.Accounts[0].Fatal, "出金件数") {
				t.Errorf("%+v", f.Accounts[0].Fatal)
			}
		}},
		{"出金額合計がトレーラと違うと口座を処理しない", func(r [][]byte) { set(r[3], MUFG.TrailerOutSum, "0000000000009") }, func(t *testing.T, f *File) {
			if !hasIssue(f.Accounts[0].Fatal, "出金額合計") {
				t.Errorf("%+v", f.Accounts[0].Fatal)
			}
		}},
		{"対象外の口座のトレーラは照合しない", func(r [][]byte) {
			r[4][MUFG.DepositType.Start-1] = '6'
			set(r[6], MUFG.TrailerInSum, "0000000000009")
		}, func(t *testing.T, f *File) {
			if f.Accounts[1].Skipped == "" || len(f.Accounts[1].Fatal) != 0 {
				t.Errorf("%+v", f.Accounts[1])
			}
		}},
		{"日付が実在しない行は読み飛ばす", func(r [][]byte) { set(r[1], MUFG.TransactionDate, "081332") }, func(t *testing.T, f *File) {
			if !hasIssue(f.Accounts[0].Issues, "預入・払出日") {
				t.Errorf("%+v", f.Accounts[0].Issues)
			}
		}},
		{"作成日より後の日付は読み飛ばす", func(r [][]byte) { set(r[1], MUFG.TransactionDate, "090101") }, func(t *testing.T, f *File) {
			if !hasIssue(f.Accounts[0].Issues, "作成日") {
				t.Errorf("%+v", f.Accounts[0].Issues)
			}
		}},
		{"1年以上前の日付は読み飛ばす（元号の読み違い）", func(r [][]byte) { set(r[1], MUFG.TransactionDate, "070101") }, func(t *testing.T, f *File) {
			if !hasIssue(f.Accounts[0].Issues, "1年以上前") {
				t.Errorf("%+v", f.Accounts[0].Issues)
			}
		}},
		{"振込依頼人名に全角（半角でないバイト）があると読み飛ばす", func(r [][]byte) { r[1][MUFG.PayerName.Start-1] = 0x83 }, func(t *testing.T, f *File) {
			if !hasIssue(f.Accounts[0].Issues, "使えない文字") {
				t.Errorf("%+v", f.Accounts[0].Issues)
			}
		}},
		{"入払区分が正しくない行は読み飛ばす", func(r [][]byte) { r[1][MUFG.Direction.Start-1] = '9' }, func(t *testing.T, f *File) {
			if !hasIssue(f.Accounts[0].Issues, "入払区分") {
				t.Errorf("%+v", f.Accounts[0].Issues)
			}
		}},
		{"トレーラの入金額合計が違うと口座を処理しない", func(r [][]byte) { set(r[3], MUFG.TrailerInSum, "0000000000001") }, func(t *testing.T, f *File) {
			if !hasIssue(f.Accounts[0].Fatal, "入金額合計") {
				t.Errorf("%+v", f.Accounts[0].Fatal)
			}
		}},
		{"トレーラのデータレコード件数が違うと口座を処理しない", func(r [][]byte) { set(r[3], MUFG.TrailerDataCount, "0000009") }, func(t *testing.T, f *File) {
			if !hasIssue(f.Accounts[0].Fatal, "データレコード件数") {
				t.Errorf("%+v", f.Accounts[0].Fatal)
			}
		}},
		{"エンドの総件数が違うとファイル全体が処理できない", func(r [][]byte) { set(r[7], MUFG.EndTotalCount, "0000000099") }, func(t *testing.T, f *File) {
			if !hasIssue(f.Fatal, "総件数") {
				t.Errorf("%+v", f.Fatal)
			}
		}},
		{"エンドの口座数が違うとファイル全体が処理できない", func(r [][]byte) { set(r[7], MUFG.EndAccountCount, "00005") }, func(t *testing.T, f *File) {
			if !hasIssue(f.Fatal, "口座数") {
				t.Errorf("%+v", f.Fatal)
			}
		}},
		{"データ区分が不明なレコードは口座を処理しない", func(r [][]byte) { r[2][0] = '7' }, func(t *testing.T, f *File) {
			if !hasIssue(f.Accounts[0].Fatal, "データ区分") {
				t.Errorf("%+v", f.Accounts[0].Fatal)
			}
		}},
		{"通知預金・定期預金は対象外", func(r [][]byte) { r[0][MUFG.DepositType.Start-1] = '6' }, func(t *testing.T, f *File) {
			if f.Accounts[0].Skipped == "" || f.Accounts[0].Processable() || len(f.Accounts[0].Deposits) != 0 {
				t.Errorf("%+v", f.Accounts[0])
			}
		}},
		{"預金種目が不明だと口座を処理しない", func(r [][]byte) { r[0][MUFG.DepositType.Start-1] = '9' }, func(t *testing.T, f *File) {
			if !hasIssue(f.Accounts[0].Fatal, "預金種目") {
				t.Errorf("%+v", f.Accounts[0].Fatal)
			}
		}},
	}
	for _, tt := range tests {
		t.Run(tt.name, func(t *testing.T) {
			b := goodBuilder()
			tt.mutate(b.Records())
			tt.check(t, parseRecords(t, b.Records()))
		})
	}
}

func TestParseStructureProblems(t *testing.T) {
	t.Run("エンドがない", func(t *testing.T) {
		r := goodBuilder().Records()
		f := parseRecords(t, r[:7])
		if !hasIssue(f.Fatal, "エンドレコードがありません") {
			t.Errorf("%+v", f.Fatal)
		}
	})
	t.Run("トレーラがないまま次のヘッダ", func(t *testing.T) {
		r := goodBuilder().Records()
		f := parseRecords(t, append(append([][]byte{}, r[:3]...), r[4:]...))
		if !hasIssue(f.Accounts[0].Fatal, "トレーラがない") {
			t.Errorf("%+v", f.Accounts[0].Fatal)
		}
	})
	t.Run("ヘッダのないデータ", func(t *testing.T) {
		r := goodBuilder().Records()
		f := parseRecords(t, r[1:])
		if !hasIssue(f.Fatal, "ヘッダのないデータ") {
			t.Errorf("%+v", f.Fatal)
		}
	})
	t.Run("エンドのあとにレコードがある", func(t *testing.T) {
		r := goodBuilder().Records()
		f := parseRecords(t, append(append([][]byte{}, r...), r[1]))
		if !hasIssue(f.Fatal, "エンドレコードのあと") {
			t.Errorf("%+v", f.Fatal)
		}
	})
	t.Run("改行のないファイルが200バイトの倍数でない", func(t *testing.T) {
		_, err := Parse(bytes.NewReader(bytes.Repeat([]byte{'1'}, 250)), MUFG)
		if !errors.Is(err, ErrRecordLength) {
			t.Errorf("err = %v", err)
		}
	})
	t.Run("改行のあるファイルで長さの違う行は読めない行として報告する", func(t *testing.T) {
		b := goodBuilder()
		data := b.Bytes(true)
		data = bytes.Replace(data, []byte("\r\n"), []byte(" \r\n"), 2) // 最初の2行を201バイトにする
		f, err := Parse(bytes.NewReader(data), MUFG)
		if err != nil {
			t.Fatal(err)
		}
		problems := len(f.Fatal)
		for _, a := range f.Accounts {
			problems += len(a.Fatal) + len(a.Issues)
		}
		if problems == 0 {
			t.Error("長さの違うレコードが報告されていない")
		}
	})
	t.Run("トレーラのあとのデータは、前の口座ではなくファイル全体の問題", func(t *testing.T) {
		r := goodBuilder().Records()
		f := parseRecords(t, [][]byte{r[0], r[1], r[2], r[3], r[1], r[7]})
		if !hasIssue(f.Fatal, "ヘッダのないデータ") || !f.Accounts[0].Processable() {
			t.Errorf("fatal=%+v account=%+v", f.Fatal, f.Accounts[0].Fatal)
		}
	})
	t.Run("エンドのあとの長さ違いの行は、ファイル全体の問題", func(t *testing.T) {
		data := append(goodBuilder().Bytes(true), []byte("XYZ\r\n")...)
		f, err := Parse(bytes.NewReader(data), MUFG)
		if err != nil {
			t.Fatal(err)
		}
		if !hasIssue(f.Fatal, "エンドレコードのあと") || !f.Accounts[1].Processable() {
			t.Errorf("fatal=%+v", f.Fatal)
		}
	})
	t.Run("ファイルの終わりの印（0x1A）は捨てる", func(t *testing.T) {
		f, err := Parse(bytes.NewReader(append(goodBuilder().Bytes(true), 0x1A)), MUFG)
		if err != nil || len(f.Fatal) != 0 {
			t.Errorf("err=%v fatal=%+v", err, f.Fatal)
		}
	})
	t.Run("CR だけの改行でも分けられる", func(t *testing.T) {
		data := bytes.ReplaceAll(goodBuilder().Bytes(true), []byte("\r\n"), []byte("\r"))
		f, err := Parse(bytes.NewReader(data), MUFG)
		if err != nil || len(f.Fatal) != 0 || len(f.Accounts) != 2 {
			t.Errorf("err=%v fatal=%+v accounts=%d", err, f.Fatal, len(f.Accounts))
		}
	})
	t.Run("空のファイル", func(t *testing.T) {
		f, err := Parse(bytes.NewReader(nil), MUFG)
		if err != nil || len(f.Fatal) == 0 {
			t.Errorf("err=%v fatal=%v", err, f.Fatal)
		}
	})
}

func TestHasFinancialEDI(t *testing.T) {
	if !(Deposit{EDI: "\uFF9E\uFF9E\uFF9FABC"}).HasFinancialEDI() {
		t.Error("EDI 情報の先頭が「゛゛゜」なら、金融 EDI")
	}
	if (Deposit{EDI: "ABC"}).HasFinancialEDI() || (Deposit{}).HasFinancialEDI() {
		t.Error("金融 EDI ではない")
	}
}

func TestDecodeText(t *testing.T) {
	got, err := decodeText([]byte{0xB6, 0xDE, 'A', ' ', ' '}) // ｶﾞA
	if err != nil || got != "ｶﾞA" {
		t.Errorf("got %q, err %v", got, err)
	}
	if _, err := decodeText([]byte{0x81, 0x40}); err == nil {
		t.Error("全角（Shift_JIS の2バイト文字）はエラー")
	}
}

func TestParseDate(t *testing.T) {
	if d, err := parseDate([]byte("060229")); err != nil || d.Format("2006-01-02") != "2024-02-29" {
		t.Errorf("閏日: %v %v", d, err)
	}
	for _, bad := range []string{"000101", "081301", "081200", "08122", "08122A", "080229"} {
		if _, err := parseDate([]byte(bad)); err == nil {
			t.Errorf("%q を受け入れた", bad)
		}
	}
}

// どんな入力でも、panic せずに結果（またはエラー）を返すこと。通常のテストでは、種になる入力だけを流す。
// 本格的に回すには `go test -fuzz FuzzParse ./internal/zengin` を使う。
func FuzzParse(f *testing.F) {
	good := goodBuilder()
	f.Add(good.Bytes(true))
	f.Add(good.Bytes(false))
	f.Add([]byte{})
	f.Add(bytes.Repeat([]byte{0xF1}, 200))
	f.Add(bytes.Repeat([]byte{'1'}, 199))
	f.Fuzz(func(t *testing.T, data []byte) {
		file, err := Parse(bytes.NewReader(data), MUFG)
		if err == nil && file == nil {
			t.Fatal("エラーも結果もない")
		}
	})
}
