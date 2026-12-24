// Package submission は、入金明細1行ごとの送信番号（UUID）を作る。
//
// 送信番号は、自社の口座と、銀行が採番した照会番号（勘定日の日＋異動明細番号）、勘定日から決まる固定の値にする。
// 同じファイルを2回流しても、期間が重なる別のファイルを流しても、同じ明細は同じ番号になるので、
// 本体（API）は2回目を登録しない。ファイルの行番号や流した日時は使わない（流すたびに変わるため）。
package submission

import (
	"crypto/sha256"
	"fmt"
	"strings"

	"github.com/nexlet13-byte/BusinessCoreSystem/tools/bank-matcher/internal/zengin"
)

// Token は、入金明細1件の送信番号を作る。
//
// bankCode は読み取りに使った定義の銀行コード（銀行の違いで番号が重ならないように加える。表示用の名前は、直すと番号が変わるので使わない）。
// 口座は支店コード・預金種目・口座番号（前の 0 を除いたもの）、明細は勘定日と照会番号で決める。
func Token(bankCode string, h zengin.Header, d zengin.Deposit) string {
	number := strings.TrimLeft(h.AccountNumber, "0")
	key := fmt.Sprintf("bank-matcher/v1|%s|%s|%c|%s|%s|%s",
		bankCode, h.BranchCode, h.DepositType, number, d.AccountingDate.Format("20060102"), d.InquiryNumber)
	sum := sha256.Sum256([]byte(key))
	b := sum[:16]
	b[6] = b[6]&0x0f | 0x50 // バージョン 5 の形（名前から決まる UUID）
	b[8] = b[8]&0x3f | 0x80 // 変種
	return fmt.Sprintf("%x-%x-%x-%x-%x", b[0:4], b[4:6], b[6:8], b[8:10], b[10:16])
}
