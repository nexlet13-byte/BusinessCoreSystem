// make-sample は、デモとテスト用の入金明細と請求先の一覧を作る。
// 実際の銀行のデータではなく、三菱UFJ銀行の公開仕様をもとに作った架空のデータ。
package main

import (
	"encoding/json"
	"fmt"
	"os"
	"path/filepath"

	"github.com/nexlet13-byte/BusinessCoreSystem/tools/bank-matcher/internal/matcher"
	"github.com/nexlet13-byte/BusinessCoreSystem/tools/bank-matcher/internal/zengin"
)

func main() {
	dir := "sample"
	if len(os.Args) > 1 {
		dir = os.Args[1]
	}
	if err := write(dir); err != nil {
		fmt.Fprintln(os.Stderr, "エラー:", err)
		os.Exit(1)
	}
}

// write は、サンプルのファイルを dir に書く。
func write(dir string) error {
	if err := os.MkdirAll(dir, 0o755); err != nil {
		return err
	}
	if err := os.WriteFile(filepath.Join(dir, "nyuukin-meisai.txt"), statement(), 0o644); err != nil {
		return err
	}
	data, err := json.MarshalIndent(customers(), "", "  ")
	if err != nil {
		return err
	}
	return os.WriteFile(filepath.Join(dir, "customers.json"), append(data, '\n'), 0o644)
}

// statement は、入金明細のサンプル（3口座、CRLF つき）。日付は令和8年12月22日。
//
// 口座1は、いろいろな判定の例。口座2は、同じ請求先への入金が口座をまたいで重なる例（両方とも預ける）と、普通に登録できる例。
// 口座3は、銀行の訂正がある例（その口座の登録は預ける）。
func statement() []byte {
	b := zengin.NewBuilder(zengin.MUFG)
	b.Header("081223", "001", zengin.DepositOrdinary, "0001234567", "ｶ)ｷｶﾝｷﾞﾖｳﾑ")
	b.Data("22000001", "081222", "081222", true, "11", 1100000, "ｶ)ﾐﾅﾄｼﾖｸﾋﾝ")   // 名称カナと完全一致、入金残と一致
	b.Data("22000002", "081222", "081222", true, "11", 549890, "ｻｸﾗﾌﾞﾂｻﾝ(ｶ")    // 手数料110円を差し引いた入金だが、口座2の同じ請求先と重なる
	b.Data("22000003", "081222", "081222", true, "11", 300000, "ｱｵｿﾞﾗｼﾖｳｼﾞ")    // 入金残より少ない
	b.Data("22000004", "081222", "081222", true, "11", 220000, "ﾀｲﾖｳﾃﾞﾝｷﾊﾝ")    // 複数の請求先に当たる
	b.Data("22000005", "081222", "081222", true, "11", 440000, "ﾔﾏﾄﾎｰﾙﾃﾞｲﾝｸﾞｽ") // 振込名義で特定
	b.Data("22000006", "081222", "081222", true, "11", 100000, "ﾔﾏﾀﾞｺｳｷﾞﾖｳ")    // 請求先なし
	b.Data("22000007", "081222", "081222", true, "10", 50000, "")               // 現金の入金（対象外）
	b.Data("22000008", "081222", "081222", false, "11", 80000, "ｶ)ﾆﾎﾝｼﾖｳｷﾞﾖｳ")  // 出金（読み飛ばし）
	b.Data("22000010", "081222", "081222", true, "11", 329835, "ﾎｸﾄﾄﾞｳﾎﾞｳ(ｶ")   // 手数料165円を差し引いた入金
	b.Data("22000009", "081222", "081222", true, "11", 220000, "ﾀｲﾖｳﾃﾞﾝｷ")      // 完全一致（前方一致の別の請求先には広がらない）
	b.Trailer()
	b.Header("081223", "002", zengin.DepositCurrent, "0007654321", "ｶ)ｷｶﾝｷﾞﾖｳﾑ")
	b.Data("22000001", "081222", "081222", true, "11", 550000, "ｻｸﾗﾌﾞﾂｻﾝ")   // 口座1の同じ請求先と重なる
	b.Data("22000002", "081222", "081222", true, "11", 330000, "ｱｵｿﾞﾗｼﾖｳｼﾞ") // 入金残と一致
	b.Trailer()
	b.Header("081223", "003", zengin.DepositCurrent, "0000111222", "ｶ)ｷｶﾝｷﾞﾖｳﾑ")
	b.Data("22000001", "081222", "081222", true, "11", 1100000, "ｶ)ﾐﾅﾄｼﾖｸﾋﾝ") // 同じ口座に訂正があるので預ける
	b.Data("22000002", "081222", "081222", false, "19", 100000, "ｶ)ﾎｶ")       // 入金の訂正（出金として届く）
	b.Trailer()
	b.End()
	return b.Bytes(true)
}

// customers は、請求先の一覧のサンプル。
func customers() []matcher.Customer {
	return []matcher.Customer{
		{ID: 1, Code: "C0001", Name: "株式会社みなと食品（架空）", NameKana: "ミナトショクヒン", Balance: 1100000},
		{ID: 2, Code: "C0002", Name: "さくら物産株式会社（架空）", NameKana: "サクラブッサン", Balance: 550000},
		{ID: 3, Code: "C0003", Name: "あおぞら商事株式会社（架空）", NameKana: "アオゾラショウジ", Balance: 330000},
		{ID: 4, Code: "C0004", Name: "たいよう電機株式会社（架空）", NameKana: "タイヨウデンキ", Balance: 220000},
		{ID: 5, Code: "C0005", Name: "たいよう電機販売株式会社（架空）", NameKana: "タイヨウデンキハンバイ", Balance: 220000},
		{ID: 7, Code: "C0007", Name: "北斗商事株式会社（架空）", NameKana: "ホクトドウボウ", Balance: 330000},
		{ID: 6, Code: "C0006", Name: "やまと運輸株式会社（架空）", NameKana: "ヤマトウンユ", Aliases: []string{"ﾔﾏﾄﾎｰﾙﾃﾞｲﾝｸﾞｽ"}, Balance: 440000},
	}
}
