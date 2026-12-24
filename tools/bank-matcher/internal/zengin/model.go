package zengin

import (
	"strings"
	"time"
)

// financialEDIPrefix は、金融 EDI 情報が付いていることを表す、EDI 情報の先頭（半角の濁点、濁点、半濁点）。
const financialEDIPrefix = "\uFF9E\uFF9E\uFF9F"

// Issue は、読み取りで見つかった問題の1件。
type Issue struct {
	// Line は、問題のあったレコードの番号（1始まり。改行のあるファイルでは行番号）。0 なら、ファイル全体の問題。
	Line int `json:"line"`
	// Message は、問題の内容。
	Message string `json:"message"`
}

// Header は、口座ごとのヘッダレコードの内容。
type Header struct {
	// CreatedOn は、作成日（データを受け取った日）。
	CreatedOn time.Time
	// BranchCode は、支店コード（3桁）。
	BranchCode string
	// BranchName は、支店名（カナ）。
	BranchName string
	// DepositType は、預金種目（'1' 普通、'2' 当座、ほか）。
	DepositType byte
	// AccountNumber は、口座番号（10桁、前を0で埋めたまま）。
	AccountNumber string
	// AccountName は、口座名。
	AccountName string
}

// Deposit は、データレコード（入出金の明細1件）の内容。
type Deposit struct {
	// Line は、レコードの番号。
	Line int
	// InquiryNumber は、銀行が採番した照会番号（8桁）。
	InquiryNumber string
	// AccountingDate は、勘定日。
	AccountingDate time.Time
	// TransactionDate は、預入・払出日（明細が発生した日）。入金日として使う。
	TransactionDate time.Time
	// Incoming は、入金か（false なら出金）。
	Incoming bool
	// Kind は、取引区分（2桁）。
	Kind string
	// Amount は、取引金額（円）。
	Amount int64
	// PayerName は、振込依頼人名（半角カナのまま、後ろの空白は除く）。
	PayerName string
	// SourceBank、SourceBranch は、仕向銀行名・仕向店名。
	SourceBank, SourceBranch string
	// EDI は、EDI 情報。
	EDI string
}

// HasFinancialEDI は、金融 EDI 情報が付いているか（EDI 情報が「゛゛゜」で始まる）。
func (d Deposit) HasFinancialEDI() bool {
	return strings.HasPrefix(d.EDI, financialEDIPrefix)
}

// Account は、1つの口座の分（ヘッダからトレーラまで）。
type Account struct {
	// Header は、ヘッダレコード。
	Header Header
	// Deposits は、読み取れた入出金の明細。
	Deposits []Deposit
	// Issues は、読めなかった明細の行など、その口座の分は処理を続けられる問題。
	Issues []Issue
	// Fatal は、この口座の分を処理してはいけない問題（ヘッダ・トレーラの不備、件数や合計の不一致など）。
	Fatal []Issue
	// Skipped は、対象外の理由（通知預金・定期預金など）。空でなければ、明細は読まない。
	Skipped string
}

// Processable は、この口座の分を処理してよいか。
func (a *Account) Processable() bool {
	return len(a.Fatal) == 0 && a.Skipped == ""
}

// File は、読み取ったファイル全体。
type File struct {
	// Layout は、読み取りに使った定義の名前（表示用）。
	Layout string
	// BankCode は、読み取りに使った定義の銀行コード（4桁）。送信番号や、本体の口座との引き当てに使う。表示用の名前と違い、変えない。
	BankCode string
	// Accounts は、口座ごとの分。
	Accounts []*Account
	// Fatal は、ファイル全体が処理できない問題（エンドがない、EBCDIC など）。
	Fatal []Issue
}
