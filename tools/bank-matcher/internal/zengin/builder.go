package zengin

import (
	"bytes"
	"fmt"
	"strings"
)

// Builder は、入出金明細のファイルを作る。テストと、デモ用のサンプルの作成に使う（実際の銀行のデータではない）。
type Builder struct {
	layout   Layout
	records  [][]byte
	accounts int
	// 口座ごとの、トレーラに書く集計。
	dataCount, inCount, outCount, inSum, outSum int64
}

// NewBuilder は、指定の定義でファイルを作る Builder を返す。
func NewBuilder(layout Layout) *Builder {
	return &Builder{layout: layout}
}

// blank は、スペースで埋めた1レコードを作る。
func (b *Builder) blank(kind byte) []byte {
	rec := bytes.Repeat([]byte{' '}, b.layout.RecordLength)
	rec[b.layout.Kind.Start-1] = kind
	return rec
}

// Header は、口座のヘッダレコードを足す。created は作成日（令和の YYMMDD）、account は口座番号（10桁）。
func (b *Builder) Header(created, branchCode string, depositType byte, account, accountName string) *Builder {
	l := b.layout
	rec := b.blank(l.HeaderKind)
	putText(rec, l.HeaderType, l.HeaderTypeValue)
	rec[l.CodeKind.Start-1] = l.CodeKindText
	putText(rec, l.CreatedOn, created)
	putText(rec, l.BranchCode, branchCode)
	putText(rec, l.BranchName, "ﾎﾝﾃﾝ")
	rec[l.DepositType.Start-1] = depositType
	putText(rec, l.AccountNumber, account)
	putText(rec, l.AccountName, accountName)
	b.records = append(b.records, rec)
	b.accounts++
	b.dataCount, b.inCount, b.outCount, b.inSum, b.outSum = 0, 0, 0, 0, 0
	return b
}

// Data は、データレコードを足す。日付は令和の YYMMDD、payer は半角カナなどの振込依頼人名。
func (b *Builder) Data(inquiry, accounting, transaction string, incoming bool, kind string, amount int64, payer string) *Builder {
	l := b.layout
	rec := b.blank(l.DataKind)
	putText(rec, l.InquiryNumber, inquiry)
	putText(rec, l.AccountingDate, accounting)
	putText(rec, l.TransactionDate, transaction)
	if incoming {
		rec[l.Direction.Start-1] = l.DirectionIn
		b.inCount++
		b.inSum += amount
	} else {
		rec[l.Direction.Start-1] = l.DirectionOut
		b.outCount++
		b.outSum += amount
	}
	putText(rec, l.TransactionKind, kind)
	putNumber(rec, l.Amount, amount)
	putText(rec, l.PayerName, payer)
	putText(rec, l.SourceBank, "ｻﾝﾌﾟﾙｷﾞﾝｺｳ")
	putText(rec, l.SourceBranch, "ﾎﾝﾃﾝ")
	b.records = append(b.records, rec)
	b.dataCount++
	return b
}

// Trailer は、ここまでのデータレコードから集計して、トレーラレコードを足す。
func (b *Builder) Trailer() *Builder {
	l := b.layout
	rec := b.blank(l.TrailerKind)
	putNumber(rec, l.TrailerInCount, b.inCount)
	putNumber(rec, l.TrailerInSum, b.inSum)
	putNumber(rec, l.TrailerOutCount, b.outCount)
	putNumber(rec, l.TrailerOutSum, b.outSum)
	putNumber(rec, l.TrailerDataCount, b.dataCount)
	b.records = append(b.records, rec)
	return b
}

// End は、エンドレコードを足す（総件数はエンド自身を含む）。
func (b *Builder) End() *Builder {
	l := b.layout
	rec := b.blank(l.EndKind)
	putNumber(rec, l.EndTotalCount, int64(len(b.records)+1))
	putNumber(rec, l.EndAccountCount, int64(b.accounts))
	b.records = append(b.records, rec)
	return b
}

// Records は、ここまでに作ったレコード（書き換えて壊れたファイルを作るテストで使う）。
func (b *Builder) Records() [][]byte {
	return b.records
}

// Bytes は、ファイルの内容を返す。crlf が true ならレコードごとに CRLF を付け、false なら改行なしでつなぐ。
func (b *Builder) Bytes(crlf bool) []byte {
	var out bytes.Buffer
	for _, rec := range b.records {
		out.Write(rec)
		if crlf {
			out.WriteString("\r\n")
		}
	}
	return out.Bytes()
}

// putText は、項目に文字列を左詰めで入れる（残りはスペース）。半角カナは Shift_JIS の1バイトにする。
func putText(rec []byte, f Field, s string) {
	encoded := encodeText(s)
	if len(encoded) > f.Len {
		panic(fmt.Sprintf("項目の長さ %d を超えています: %q", f.Len, s))
	}
	copy(rec[f.Start-1:f.Start-1+f.Len], bytes.Repeat([]byte{' '}, f.Len))
	copy(rec[f.Start-1:], encoded)
}

// putNumber は、項目に数を右詰めで入れる（前は0で埋める）。
func putNumber(rec []byte, f Field, n int64) {
	s := fmt.Sprintf("%0*d", f.Len, n)
	if len(s) > f.Len {
		panic(fmt.Sprintf("項目の長さ %d を超えています: %d", f.Len, n))
	}
	copy(rec[f.Start-1:], s)
}

// encodeText は、ASCII と半角カナの文字列を、Shift_JIS の1バイト文字のバイト列にする。
func encodeText(s string) []byte {
	var out []byte
	for _, r := range s {
		switch {
		case r >= 0x20 && r <= 0x7E:
			out = append(out, byte(r))
		case r >= 0xFF61 && r <= 0xFF9F:
			out = append(out, byte(0xA1+int(r-0xFF61)))
		default:
			panic(fmt.Sprintf("半角で表せない文字です: %q", strings.ToValidUTF8(string(r), "?")))
		}
	}
	return out
}
