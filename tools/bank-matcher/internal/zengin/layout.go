// Package zengin は、銀行の入出金明細（全銀形式・標準フォーマットの固定長ファイル）を読む。
//
// 項目の位置は、読み取りの処理（parse.go）から分けて、銀行ごとの定義（Layout）として持つ。
// 別の銀行の形式に対応するときは、Layout を足す。
package zengin

// Field は、固定長のレコードの中の1つの項目。位置は1始まりのバイト位置。
type Field struct {
	// Start は、項目の先頭のバイト位置（1始まり）。
	Start int
	// Len は、項目のバイト数。
	Len int
}

// Of は、レコードから、この項目のバイト列を取り出す。レコードの長さは呼び出し側が確認しておく。
func (f Field) Of(record []byte) []byte {
	return record[f.Start-1 : f.Start-1+f.Len]
}

// End は、項目の最後のバイト位置（1始まり）。
func (f Field) End() int {
	return f.Start + f.Len - 1
}

// Layout は、ある銀行の入出金明細の項目の位置の定義。
type Layout struct {
	// Name は、定義の名前（レポートに出す）。
	Name string
	// BankCode は、この定義の銀行の銀行コード（4桁）。ファイルには銀行コードがないので、本体の自社の口座との引き当てに使う。
	BankCode string
	// RecordLength は、1レコードのバイト数。
	RecordLength int

	// HeaderKind、DataKind、TrailerKind、EndKind は、データ区分の値。
	HeaderKind, DataKind, TrailerKind, EndKind byte

	// Kind は、データ区分の項目（どのレコードも先頭）。
	Kind Field

	// HeaderType は、ヘッダの種別コードの項目で、HeaderTypeValue がその値（入出金取引明細）。
	HeaderType      Field
	HeaderTypeValue string
	// CodeKind は、ヘッダの文字コード区分。CodeKindText が文字（Shift_JIS）、CodeKindEBCDIC が EBCDIC。
	CodeKind       Field
	CodeKindText   byte
	CodeKindEBCDIC byte
	// CreatedOn は、ヘッダの作成日（和暦 YYMMDD）。
	CreatedOn Field
	// BranchCode、BranchName、DepositType、AccountNumber、AccountName は、ヘッダの口座を特定する項目。
	BranchCode, BranchName, DepositType, AccountNumber, AccountName Field

	// InquiryNumber は、データの照会番号（銀行が採番。勘定日の日＋異動明細番号）。
	InquiryNumber Field
	// AccountingDate、TransactionDate は、データの勘定日・預入払出日（和暦 YYMMDD）。
	AccountingDate, TransactionDate Field
	// Direction は、入払区分。DirectionIn が入金、DirectionOut が出金。
	Direction    Field
	DirectionIn  byte
	DirectionOut byte
	// TransactionKind は、取引区分（2桁）。
	TransactionKind Field
	// Amount は、取引金額。
	Amount Field
	// PayerName は、振込依頼人名。
	PayerName Field
	// SourceBank、SourceBranch は、仕向銀行名・仕向店名。
	SourceBank, SourceBranch Field
	// EDI は、EDI 情報。
	EDI Field

	// TrailerInCount、TrailerInSum、TrailerOutCount、TrailerOutSum は、トレーラの入金・出金の件数と合計。
	TrailerInCount, TrailerInSum, TrailerOutCount, TrailerOutSum Field
	// TrailerDataCount は、トレーラのデータレコード件数。
	TrailerDataCount Field

	// EndTotalCount、EndAccountCount は、エンドのレコード総件数と口座数。
	EndTotalCount, EndAccountCount Field
}

// 取引区分と預金種目の値（三菱UFJ銀行の仕様）。
const (
	// KindTransfer は、取引区分「11：振込」。
	KindTransfer = "11"
	// KindCorrection は、取引区分「19：訂正」。
	KindCorrection = "19"
	// DepositOrdinary は、預金種目「1：普通預金」。
	DepositOrdinary = '1'
	// DepositCurrent は、預金種目「2：当座預金」。
	DepositCurrent = '2'
)

// MUFG は、三菱UFJ銀行の入出金明細（全銀形式・標準フォーマット、200バイト）の定義。
// 仕様書：https://web.bizstn.bk.mufg.jp/biz/help/pdf/zengin_nyuushukkin_zengin.pdf
var MUFG = Layout{
	Name:         "三菱UFJ銀行 入出金明細（全銀形式・標準フォーマット）",
	BankCode:     "0005",
	RecordLength: 200,

	HeaderKind: '1', DataKind: '2', TrailerKind: '8', EndKind: '9',

	Kind: Field{1, 1},

	HeaderType:      Field{2, 2},
	HeaderTypeValue: "03",
	CodeKind:        Field{4, 1},
	CodeKindText:    '0',
	CodeKindEBCDIC:  '1',
	CreatedOn:       Field{5, 6},
	BranchCode:      Field{42, 3},
	BranchName:      Field{45, 15},
	DepositType:     Field{63, 1},
	AccountNumber:   Field{64, 10},
	AccountName:     Field{74, 40},

	InquiryNumber:   Field{2, 8},
	AccountingDate:  Field{10, 6},
	TransactionDate: Field{16, 6},
	Direction:       Field{22, 1},
	DirectionIn:     '1',
	DirectionOut:    '2',
	TransactionKind: Field{23, 2},
	Amount:          Field{25, 12},
	PayerName:       Field{82, 48},
	SourceBank:      Field{130, 15},
	SourceBranch:    Field{145, 15},
	EDI:             Field{180, 20},

	TrailerInCount:   Field{2, 6},
	TrailerInSum:     Field{8, 13},
	TrailerOutCount:  Field{21, 6},
	TrailerOutSum:    Field{27, 13},
	TrailerDataCount: Field{55, 7},

	EndTotalCount:   Field{2, 10},
	EndAccountCount: Field{12, 5},
}
