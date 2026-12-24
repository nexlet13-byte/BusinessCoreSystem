package zengin

import (
	"bytes"
	"errors"
	"fmt"
	"io"
	"strings"
	"time"
)

// maxAge は、作成日からさかのぼって許す明細の日付の範囲。これより古い日付は、元号の読み違いなどを疑って読めない行にする。
const maxAge = 366 * 24 * time.Hour

// reiwaBase は、令和の年に足して西暦にする値（令和1年 = 2019年）。
const reiwaBase = 2018

// ErrRecordLength は、改行がないファイルの大きさが、レコードの長さの倍数でないときの誤り。
var ErrRecordLength = errors.New("ファイルの大きさがレコードの長さの倍数ではありません")

// Parse は、入出金明細を読んで、口座ごとの内容と、見つかった問題を返す。
//
// 読み取りの方針：
//   - ファイル全体が読めないとき（空、レコードの長さが合わない、EBCDIC など）は、File.Fatal に入れる。
//   - 口座ごとの不備（ヘッダ・トレーラの誤り、件数や合計の不一致）は、その口座の Fatal に入れ、その口座は処理しない。
//   - 明細1行の誤り（数字でない、日付が正しくないなど）は、その口座の Issues に入れ、その行だけ読み飛ばす。
//
// 入力は、改行のあるファイル（CRLF・LF）も、改行のない200バイトずつのファイルも読める。
func Parse(r io.Reader, layout Layout) (*File, error) {
	raw, err := io.ReadAll(r)
	if err != nil {
		return nil, fmt.Errorf("ファイルを読めません: %w", err)
	}
	records, err := split(raw, layout.RecordLength)
	if err != nil {
		return nil, err
	}

	p := &parser{layout: layout, file: &File{Layout: layout.Name, BankCode: layout.BankCode}, total: len(records)}
	if len(records) == 0 {
		p.file.Fatal = append(p.file.Fatal, Issue{Message: "レコードが1件もありません"})
		return p.file, nil
	}
	for i, rec := range records {
		p.record(i+1, rec)
	}
	p.finish()
	return p.file, nil
}

// split は、ファイルをレコードに分ける。
func split(raw []byte, length int) ([][]byte, error) {
	// 古いシステムが付ける、ファイルの終わりの印（0x1A）は捨てる。
	raw = bytes.TrimRight(raw, "\x1a")
	if bytes.IndexByte(raw, '\n') >= 0 || bytes.IndexByte(raw, '\r') >= 0 {
		// 改行は、CRLF・LF・CR のどれでもよい。
		normalized := bytes.ReplaceAll(bytes.ReplaceAll(raw, []byte("\r\n"), []byte{'\n'}), []byte{'\r'}, []byte{'\n'})
		var records [][]byte
		for _, line := range bytes.Split(normalized, []byte{'\n'}) {
			if len(line) == 0 {
				continue
			}
			records = append(records, line)
		}
		return records, nil
	}
	if len(raw)%length != 0 {
		return nil, fmt.Errorf("%w（%dバイト、レコード長%d）", ErrRecordLength, len(raw), length)
	}
	records := make([][]byte, 0, len(raw)/length)
	for i := 0; i < len(raw); i += length {
		records = append(records, raw[i:i+length])
	}
	return records, nil
}

// parser は、読み取りの途中の状態。
type parser struct {
	layout Layout
	file   *File
	// total は、ファイルのレコードの総数。
	total int
	// cur は、読んでいる口座。ヘッダの前は nil。
	cur *Account
	// curClosed は、cur のトレーラを読んだか。
	curClosed bool
	// ended は、エンドを読んだか。
	ended bool
	// tally は、cur のデータレコードの集計（トレーラとの照合用）。
	tally tally
	// seen は、cur の口座で読んだ照会番号（重複の検査用）。
	seen map[string]bool
}

// tally は、トレーラと照合するための、データレコードの件数と合計。
type tally struct {
	records           int
	inCount, outCount int64
	inSum, outSum     int64
	unreadable        bool
}

// bad は、問題を記録する。fatal が true なら、読んでいる口座が処理できない問題。
// 口座の外（ヘッダの前、トレーラのあと、エンドのあと）の問題は、どの口座のせいでもないので、ファイル全体の問題にする。
func (p *parser) bad(line int, fatal bool, format string, args ...any) {
	issue := Issue{Line: line, Message: fmt.Sprintf(format, args...)}
	switch {
	case p.cur == nil || p.curClosed || p.ended:
		p.file.Fatal = append(p.file.Fatal, issue)
	case fatal:
		p.cur.Fatal = append(p.cur.Fatal, issue)
	default:
		p.cur.Issues = append(p.cur.Issues, issue)
	}
}

// record は、レコード1件を読む。
func (p *parser) record(line int, rec []byte) {
	l := p.layout
	if p.ended {
		p.file.Fatal = append(p.file.Fatal, Issue{Line: line, Message: "エンドレコードのあとにレコードがあります"})
		return
	}
	if len(rec) != l.RecordLength {
		// 長さが違うレコードは、区分も信用できない。読めない行として扱う（口座の途中なら、トレーラの照合ができなくなる）。
		p.tallyUnreadable()
		p.bad(line, false, "レコードの長さが%dバイトではありません（%dバイト）", l.RecordLength, len(rec))
		return
	}
	switch rec[0] {
	case l.HeaderKind:
		p.header(line, rec)
	case l.DataKind:
		p.data(line, rec)
	case l.TrailerKind:
		p.trailer(line, rec)
	case l.EndKind:
		p.end(line, rec)
	default:
		p.tallyUnreadable()
		if rec[0] >= 0xF0 && rec[0] <= 0xF9 {
			// EBCDIC の数字（0xF0〜0xF9）で始まるレコード。ヘッダのコード区分まで読む前に、文字コードで分かる。
			p.bad(line, true, "文字コードが EBCDIC のファイルと思われます（先頭バイト 0x%02X）。EBCDIC のファイルには対応していません", rec[0])
			return
		}
		p.bad(line, true, "データ区分が正しくありません（%q）", string(rec[:1]))
	}
}

// header は、ヘッダレコードを読む。
func (p *parser) header(line int, rec []byte) {
	l := p.layout
	if p.cur != nil && !p.curClosed {
		p.bad(line, true, "トレーラがないまま、次のヘッダが始まりました")
	}
	acc := &Account{}
	p.file.Accounts = append(p.file.Accounts, acc)
	p.cur, p.curClosed, p.tally, p.seen = acc, false, tally{}, map[string]bool{}

	if got := string(l.HeaderType.Of(rec)); got != l.HeaderTypeValue {
		p.bad(line, true, "種別コードが%qではありません（%q）", l.HeaderTypeValue, got)
	}
	switch code := l.CodeKind.Of(rec)[0]; code {
	case l.CodeKindText:
	case l.CodeKindEBCDIC:
		p.bad(line, true, "文字コードが EBCDIC のファイルには対応していません")
	default:
		p.bad(line, true, "文字コード区分が正しくありません（%q）", string(code))
	}
	created, err := parseDate(l.CreatedOn.Of(rec))
	if err != nil {
		p.bad(line, true, "作成日が正しくありません: %v", err)
	}
	acc.Header.CreatedOn = created
	acc.Header.BranchCode = string(l.BranchCode.Of(rec))
	acc.Header.AccountNumber = string(l.AccountNumber.Of(rec))
	acc.Header.DepositType = l.DepositType.Of(rec)[0]
	if _, err := parseDigits(l.BranchCode.Of(rec)); err != nil {
		p.bad(line, true, "支店コードが数字ではありません")
	}
	if _, err := parseDigits(l.AccountNumber.Of(rec)); err != nil {
		p.bad(line, true, "口座番号が数字ではありません")
	}
	if name, err := decodeText(l.BranchName.Of(rec)); err == nil {
		acc.Header.BranchName = name
	}
	if name, err := decodeText(l.AccountName.Of(rec)); err == nil {
		acc.Header.AccountName = name
	}
	if t := acc.Header.DepositType; t != DepositOrdinary && t != DepositCurrent {
		switch t {
		case '5', '6':
			acc.Skipped = "通知預金・定期預金は対象外です"
		default:
			p.bad(line, true, "預金種目が正しくありません（%q）", string(t))
		}
	}
}

// data は、データレコードを読む。
func (p *parser) data(line int, rec []byte) {
	l := p.layout
	if p.cur == nil || p.curClosed {
		p.bad(line, true, "ヘッダのないデータレコードです")
		return
	}
	p.tally.records++
	if p.cur.Skipped != "" {
		return
	}

	dir := l.Direction.Of(rec)[0]
	amount, amountErr := parseDigits(l.Amount.Of(rec))
	if (dir != l.DirectionIn && dir != l.DirectionOut) || amountErr != nil {
		p.tallyUnreadable()
	} else if dir == l.DirectionIn {
		p.tally.inCount++
		p.tally.inSum += amount
	} else {
		p.tally.outCount++
		p.tally.outSum += amount
	}

	d, err := p.deposit(line, rec, dir, amount, amountErr)
	if err != nil {
		p.bad(line, false, "%v", err)
		return
	}
	p.cur.Deposits = append(p.cur.Deposits, d)
}

// deposit は、データレコードの項目を取り出して検査する。誤りがあれば、その内容を返す。
func (p *parser) deposit(line int, rec []byte, dir byte, amount int64, amountErr error) (Deposit, error) {
	l := p.layout
	d := Deposit{Line: line, Amount: amount, Incoming: dir == l.DirectionIn}
	if dir != l.DirectionIn && dir != l.DirectionOut {
		return d, fmt.Errorf("入払区分が正しくありません（%q）", string(dir))
	}
	if amountErr != nil {
		return d, fmt.Errorf("取引金額が数字ではありません: %w", amountErr)
	}
	if _, err := parseDigits(l.InquiryNumber.Of(rec)); err != nil {
		return d, errors.New("照会番号が数字ではありません")
	}
	d.InquiryNumber = string(l.InquiryNumber.Of(rec))
	if _, err := parseDigits(l.TransactionKind.Of(rec)); err != nil {
		return d, errors.New("取引区分が数字ではありません")
	}
	d.Kind = string(l.TransactionKind.Of(rec))

	var err error
	if d.AccountingDate, err = parseDate(l.AccountingDate.Of(rec)); err != nil {
		return d, fmt.Errorf("勘定日が正しくありません: %w", err)
	}
	if d.TransactionDate, err = parseDate(l.TransactionDate.Of(rec)); err != nil {
		return d, fmt.Errorf("預入・払出日が正しくありません: %w", err)
	}
	// 照会番号は、勘定日の日（2桁）＋異動明細番号（6桁）。二重取り込みの防止の元になるので、形と重複を確かめる。
	if want := fmt.Sprintf("%02d", d.AccountingDate.Day()); d.InquiryNumber[:2] != want {
		return d, fmt.Errorf("照会番号（%s）の先頭2桁が勘定日の日（%s）と一致しません", d.InquiryNumber, want)
	}
	if p.seen[d.InquiryNumber] {
		return d, fmt.Errorf("照会番号（%s）が、この口座の中で重複しています", d.InquiryNumber)
	}
	p.seen[d.InquiryNumber] = true
	if created := p.cur.Header.CreatedOn; !created.IsZero() {
		if d.TransactionDate.After(created) {
			return d, fmt.Errorf("預入・払出日（%s）が作成日（%s）より後です。元号の読み違いかもしれません", ymd(d.TransactionDate), ymd(created))
		}
		if created.Sub(d.TransactionDate) > maxAge {
			return d, fmt.Errorf("預入・払出日（%s）が作成日（%s）より1年以上前です。元号の読み違いかもしれません", ymd(d.TransactionDate), ymd(created))
		}
	}
	if d.PayerName, err = decodeText(l.PayerName.Of(rec)); err != nil {
		return d, fmt.Errorf("振込依頼人名に使えない文字があります: %w", err)
	}
	// 仕向銀行・仕向店・EDI 情報は参考の項目なので、読めなくても行は捨てない。
	d.SourceBank, _ = decodeText(l.SourceBank.Of(rec))
	d.SourceBranch, _ = decodeText(l.SourceBranch.Of(rec))
	d.EDI, _ = decodeText(l.EDI.Of(rec))
	return d, nil
}

// trailer は、トレーラレコードを読んで、データレコードの集計と照合する。
func (p *parser) trailer(line int, rec []byte) {
	l := p.layout
	if p.cur == nil || p.curClosed {
		p.bad(line, true, "ヘッダのないトレーラレコードです")
		return
	}
	// トレーラの検査の問題は、この口座の問題として記録したいので、検査のあとで「閉じた」ことにする。
	defer func() { p.curClosed = true }()
	if p.cur.Skipped != "" {
		return
	}
	if p.tally.unreadable {
		// 金額や入払区分が読めない行があると、件数と合計の照合ができない。照合は金額の化けを見つける唯一の手段なので、この口座は処理しない。
		p.bad(line, true, "金額・入払区分・レコードの長さが読めない行があり、トレーラの件数と合計の照合ができません")
	}
	fields := []struct {
		name string
		f    Field
		got  int64
		want int64
		skip bool
	}{
		{name: "入金件数", f: l.TrailerInCount, want: p.tally.inCount, skip: p.tally.unreadable},
		{name: "入金額合計", f: l.TrailerInSum, want: p.tally.inSum, skip: p.tally.unreadable},
		{name: "出金件数", f: l.TrailerOutCount, want: p.tally.outCount, skip: p.tally.unreadable},
		{name: "出金額合計", f: l.TrailerOutSum, want: p.tally.outSum, skip: p.tally.unreadable},
		{name: "データレコード件数", f: l.TrailerDataCount, want: int64(p.tally.records)},
	}
	for _, f := range fields {
		got, err := parseDigits(f.f.Of(rec))
		if err != nil {
			p.bad(line, true, "トレーラの%sが数字ではありません", f.name)
			continue
		}
		if !f.skip && got != f.want {
			p.bad(line, true, "トレーラの%sが明細と一致しません（トレーラ %d、明細 %d）", f.name, got, f.want)
		}
	}
}

// end は、エンドレコードを読んで、総件数と口座数を確認する。
func (p *parser) end(line int, rec []byte) {
	l := p.layout
	if p.cur != nil && !p.curClosed {
		p.bad(line, true, "トレーラがないまま、エンドが来ました")
	}
	p.ended = true
	total, err := parseDigits(l.EndTotalCount.Of(rec))
	if err != nil {
		p.file.Fatal = append(p.file.Fatal, Issue{Line: line, Message: "エンドのレコード総件数が数字ではありません"})
	} else if total != int64(p.total) {
		p.file.Fatal = append(p.file.Fatal, Issue{Line: line, Message: fmt.Sprintf("エンドのレコード総件数が一致しません（エンド %d、ファイル %d）", total, p.total)})
	}
	accounts, err := parseDigits(l.EndAccountCount.Of(rec))
	if err != nil {
		p.file.Fatal = append(p.file.Fatal, Issue{Line: line, Message: "エンドの口座数が数字ではありません"})
	} else if accounts != int64(len(p.file.Accounts)) {
		p.file.Fatal = append(p.file.Fatal, Issue{Line: line, Message: fmt.Sprintf("エンドの口座数が一致しません（エンド %d、ファイル %d）", accounts, len(p.file.Accounts))})
	}
}

// finish は、最後まで読んだあとの確認をする。
func (p *parser) finish() {
	if p.cur != nil && !p.curClosed {
		p.cur.Fatal = append(p.cur.Fatal, Issue{Message: "トレーラがありません"})
	}
	if !p.ended {
		p.file.Fatal = append(p.file.Fatal, Issue{Message: "エンドレコードがありません"})
	}
	if len(p.file.Accounts) == 0 && len(p.file.Fatal) == 0 {
		p.file.Fatal = append(p.file.Fatal, Issue{Message: "ヘッダレコードがありません"})
	}
}

// tallyUnreadable は、集計に入れられないレコードがあったことを覚える（トレーラの件数・合計の照合ができなくなる）。
func (p *parser) tallyUnreadable() {
	p.tally.unreadable = true
}

// parseDigits は、数字だけのバイト列を数にする。空や数字以外が混じっていればエラー。
func parseDigits(b []byte) (int64, error) {
	if len(b) == 0 {
		return 0, errors.New("空です")
	}
	var n int64
	for _, c := range b {
		if c < '0' || c > '9' {
			return 0, fmt.Errorf("数字以外の文字があります（%q）", string(b))
		}
		n = n*10 + int64(c-'0')
	}
	return n, nil
}

// parseDate は、和暦（令和）の YYMMDD を日付にする。実在しない日付はエラー。
func parseDate(b []byte) (time.Time, error) {
	n, err := parseDigits(b)
	if err != nil || len(b) != 6 {
		return time.Time{}, fmt.Errorf("YYMMDD ではありません（%q）", string(b))
	}
	year, month, day := int(n/10000), int(n/100%100), int(n%100)
	if year < 1 {
		return time.Time{}, fmt.Errorf("年が正しくありません（%q）", string(b))
	}
	t := time.Date(reiwaBase+year, time.Month(month), day, 0, 0, 0, 0, time.UTC)
	if t.Month() != time.Month(month) || t.Day() != day {
		return time.Time{}, fmt.Errorf("実在しない日付です（%q）", string(b))
	}
	return t, nil
}

// ymd は、日付を表示用の文字列にする。
func ymd(t time.Time) string {
	return t.Format("2006-01-02")
}

// decodeText は、半角のバイト列（Shift_JIS の1バイト文字）を文字列にし、後ろの空白を除く。
// 0x20〜0x7E は ASCII、0xA1〜0xDF は半角カナ（U+FF61〜U+FF9F）。それ以外のバイトはエラー。
func decodeText(b []byte) (string, error) {
	var sb strings.Builder
	for _, c := range b {
		switch {
		case c >= 0x20 && c <= 0x7E:
			sb.WriteByte(c)
		case c >= 0xA1 && c <= 0xDF:
			sb.WriteRune(rune(0xFF61 + int(c-0xA1)))
		default:
			return "", fmt.Errorf("使えないバイト 0x%02X", c)
		}
	}
	return strings.TrimRight(sb.String(), " "), nil
}
