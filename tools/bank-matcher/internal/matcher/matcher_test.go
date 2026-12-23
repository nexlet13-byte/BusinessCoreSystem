package matcher

import "testing"

// testCustomers は、照合のテスト用の請求先。
func testCustomers() []Customer {
	return []Customer{
		{ID: 1, Code: "C1", NameKana: "ミナトショクヒン", Balance: 1100000},
		{ID: 2, Code: "C2", NameKana: "サクラブッサン", Balance: 550000},
		{ID: 3, Code: "C3", NameKana: "タイヨウデンキ", Balance: 220000},
		{ID: 4, Code: "C4", NameKana: "タイヨウデンキハンバイ", Balance: 220000},
		{ID: 5, Code: "C5", NameKana: "ヤマトウンユ", Aliases: []string{"ﾔﾏﾄﾎｰﾙﾃﾞｲﾝｸﾞｽ"}, Balance: 440000},
		{ID: 6, Code: "C6", NameKana: "ゼロザンコ", Balance: 0},
		{ID: 7, Code: "C7", NameKana: "ミナトボウエキ", Balance: 10000},
		{ID: 8, Code: "C8", NameKana: "ミナ", Balance: 5000},
	}
}

func TestMatch(t *testing.T) {
	m := New(testCustomers(), DefaultFees)
	tests := []struct {
		name       string
		payer      string
		amount     int64
		decision   Decision
		reason     Reason
		code       string
		tier       Tier
		fee        int64
		difference int64
	}{
		{"完全一致で入金残と一致", "ｶ)ﾐﾅﾄｼﾖｸﾋﾝ", 1100000, Register, ReasonNone, "C1", TierExact, 0, 0},
		{"手数料110円を差し引いた入金", "ｻｸﾗﾌﾞﾂｻﾝ", 549890, Register, ReasonNone, "C2", TierExact, 110, 110},
		{"手数料165円を差し引いた入金", "ｻｸﾗﾌﾞﾂｻﾝ", 549835, Register, ReasonNone, "C2", TierExact, 165, 165},
		{"手数料の候補にない差は預ける", "ｻｸﾗﾌﾞﾂｻﾝ", 549000, Hold, ReasonShort, "C2", TierExact, 0, 1000},
		{"入金残より多いと預ける", "ｻｸﾗﾌﾞﾂｻﾝ", 560000, Hold, ReasonOver, "C2", TierExact, 0, -10000},
		{"入金残がないと預ける", "ｾﾞﾛｻﾞﾝｺ", 1000, Hold, ReasonNoBalance, "C6", TierExact, 0, -1000},
		{"振込名義で特定する", "ﾔﾏﾄﾎｰﾙﾃﾞｲﾝｸﾞｽ", 440000, Register, ReasonNone, "C5", TierAlias, 0, 0},
		{"請求先に当たらない", "ﾔﾏﾀﾞｺｳｷﾞﾖｳ", 100000, Hold, ReasonNoMatch, "", TierNone, 0, 0},
		{"名前が空", "", 100000, Hold, ReasonNoMatch, "", TierNone, 0, 0},
		{"完全一致が1件あれば前方一致の別の請求先には広がらない", "ﾀｲﾖｳﾃﾞﾝｷ", 220000, Register, ReasonNone, "C3", TierExact, 0, 0},
		{"前方一致で複数の請求先に当たると預ける", "ﾀｲﾖｳﾃﾞﾝｷﾊﾝ", 220000, Hold, ReasonAmbiguous, "", TierPrefix, 0, 0},
		{"前方一致だけで特定したものは、金額が合っても預ける（別の会社に当たることがある）", "ﾐﾅﾄｼﾖｸ", 1100000, Hold, ReasonPrefix, "C1", TierPrefix, 0, 0},
		{"請求先より長い名前（別の会社）が前方一致しても登録しない", "ﾐﾅﾄｼﾖｸﾋﾝｹﾝｾﾂ(ｶ", 1100000, Hold, ReasonPrefix, "C1", TierPrefix, 0, 0},
		{"入金額が0円なら、手数料の候補と入金残が同額でも登録しない", "ｻｸﾗﾌﾞﾂｻﾝ", 0, Hold, ReasonNoAmount, "C2", TierExact, 0, 550000},
		{"短すぎる名前は前方一致にしない", "ﾐﾅﾄ", 5000, Hold, ReasonNoMatch, "", TierNone, 0, 0},
	}
	for _, tt := range tests {
		t.Run(tt.name, func(t *testing.T) {
			got := m.Match(tt.payer, tt.amount)
			if got.Decision != tt.decision || got.Reason != tt.reason || got.Tier != tt.tier || got.Fee != tt.fee {
				t.Fatalf("Match(%q, %d) = {%v %q tier=%v fee=%d}, want {%v %q tier=%v fee=%d}",
					tt.payer, tt.amount, got.Decision, got.Reason, got.Tier, got.Fee, tt.decision, tt.reason, tt.tier, tt.fee)
			}
			code := ""
			if got.Customer != nil {
				code = got.Customer.Code
			}
			if code != tt.code {
				t.Errorf("請求先 = %q, want %q", code, tt.code)
			}
			if got.Customer != nil && got.Difference != tt.difference {
				t.Errorf("差 = %d, want %d", got.Difference, tt.difference)
			}
		})
	}
}

// 複数の請求先に当たったとき、候補は Id の順に並ぶ。
func TestMatchCandidatesOrdered(t *testing.T) {
	got := New(testCustomers(), DefaultFees).Match("ﾀｲﾖｳﾃﾞﾝｷﾊﾝ", 220000)
	if len(got.Candidates) != 2 || got.Candidates[0].Code != "C3" || got.Candidates[1].Code != "C4" {
		t.Fatalf("候補 = %v", got.Candidates)
	}
}

// 手数料の候補を変えられる。
func TestMatchCustomFees(t *testing.T) {
	m := New(testCustomers(), []int64{500})
	if got := m.Match("ｻｸﾗﾌﾞﾂｻﾝ", 549500); got.Decision != Register || got.Fee != 500 {
		t.Errorf("手数料500円: %+v", got)
	}
	if got := m.Match("ｻｸﾗﾌﾞﾂｻﾝ", 549890); got.Decision != Hold {
		t.Errorf("候補にない手数料は預ける: %+v", got)
	}
}
