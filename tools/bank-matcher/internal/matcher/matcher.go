// Package matcher は、入金（振込人名と金額）から、請求先を特定し、自動で登録してよいかを判定する。
package matcher

import (
	"sort"
	"strings"

	"github.com/nexlet13-byte/BusinessCoreSystem/tools/bank-matcher/internal/normalize"
)

// minPrefixRunes は、前方一致で比べるときの、短いほうの名前の最小の文字数。短すぎる名前は、別の請求先に当たりやすい。
const minPrefixRunes = 4

// DefaultFees は、振込手数料として差し引かれる額の既定値（円）。
var DefaultFees = []int64{110, 165, 220, 330}

// Customer は、照合の対象にする請求先。
type Customer struct {
	// ID は、本体の得意先の Id。
	ID int `json:"id"`
	// Code は、得意先コード。
	Code string `json:"code"`
	// Name は、得意先の名称（レポートの表示用）。
	Name string `json:"name"`
	// NameKana は、名称カナ。
	NameKana string `json:"nameKana"`
	// Aliases は、人が確定した振込名義（振込人名のカナ）。
	Aliases []string `json:"aliases"`
	// Balance は、入金残（最新の請求書の今回請求額 − 請求後の入金）。
	Balance int64 `json:"balance"`
}

// Tier は、名前がどの強さで一致したか。
type Tier int

const (
	// TierNone は、一致なし。
	TierNone Tier = iota
	// TierAlias は、振込名義（人が登録したもの）と完全一致。
	TierAlias
	// TierExact は、名称カナと完全一致。
	TierExact
	// TierPrefix は、名称カナと前方一致。
	TierPrefix
)

// String は、一致の強さの表示名。
func (t Tier) String() string {
	switch t {
	case TierAlias:
		return "振込名義"
	case TierExact:
		return "名称カナ（完全一致）"
	case TierPrefix:
		return "名称カナ（前方一致）"
	default:
		return "一致なし"
	}
}

// Decision は、判定の結果。
type Decision int

const (
	// Register は、自動で登録してよい。
	Register Decision = iota
	// Hold は、未消込として本体に預ける（人が確定する）。
	Hold
)

// Reason は、預ける理由。
type Reason string

const (
	// ReasonNone は、理由なし（登録する）。
	ReasonNone Reason = ""
	// ReasonNoMatch は、振込人名に当たる請求先がない。
	ReasonNoMatch Reason = "請求先を特定できません"
	// ReasonAmbiguous は、複数の請求先に当たった。
	ReasonAmbiguous Reason = "複数の請求先に当たりました"
	// ReasonPrefix は、名称カナの前方一致だけで特定できた。別の会社に当たることがあるので、自動では登録しない。
	ReasonPrefix Reason = "名前が前方一致のため確認が必要です"
	// ReasonNoAmount は、入金額が0円以下。
	ReasonNoAmount Reason = "入金額が0円以下です"
	// ReasonNoBalance は、請求先は特定できたが、入金残がない。
	ReasonNoBalance Reason = "入金残がありません"
	// ReasonShort は、入金額が入金残より少ない。
	ReasonShort Reason = "入金額が入金残より少ないです"
	// ReasonOver は、入金額が入金残より多い。
	ReasonOver Reason = "入金額が入金残より多いです"
)

// Result は、入金1件の判定結果。
type Result struct {
	// Decision は、登録するか預けるか。
	Decision Decision
	// Reason は、預ける理由（登録するときは空）。
	Reason Reason
	// Customer は、特定した請求先（特定できなければ nil）。
	Customer *Customer
	// Tier は、名前の一致の強さ。
	Tier Tier
	// Fee は、差し引かれた振込手数料（登録するときだけ。なければ 0）。
	Fee int64
	// Difference は、入金残 − 入金額（預けるときの参考。マイナスは入金額が多い）。
	Difference int64
	// Candidates は、複数の請求先に当たったときの候補。
	Candidates []*Customer
}

// Matcher は、請求先の一覧から作る照合器。
type Matcher struct {
	customers []*Customer
	// names は、請求先ごとの正規化した名前（名称カナ）。
	names []string
	// aliases は、請求先ごとの正規化した振込名義。
	aliases [][]string
	fees    map[int64]bool
}

// New は、請求先の一覧と、振込手数料の候補から照合器を作る。
func New(customers []Customer, fees []int64) *Matcher {
	m := &Matcher{fees: map[int64]bool{}}
	for _, f := range fees {
		m.fees[f] = true
	}
	for i := range customers {
		c := &customers[i]
		m.customers = append(m.customers, c)
		m.names = append(m.names, normalize.Kana(c.NameKana))
		var aliases []string
		for _, a := range c.Aliases {
			if n := normalize.Kana(a); n != "" {
				aliases = append(aliases, n)
			}
		}
		m.aliases = append(m.aliases, aliases)
	}
	return m
}

// Match は、振込人名と入金額から、請求先の特定と登録の可否を判定する。
//
// 名前は、振込名義の完全一致 → 名称カナの完全一致 → 名称カナの前方一致の順に調べ、
// 当たる段があれば、その段の中で決める（その段で複数に当たれば「複数の請求先」）。弱い段には落ちない。
// 特定できたら、入金額を入金残と比べる。入金残と一致、または入金残から手数料の候補を引いた額と一致するときだけ登録する。
// ただし、前方一致だけで特定したものは、別の会社に当たることがあるので登録せず、候補として預ける。
func (m *Matcher) Match(payerName string, amount int64) Result {
	name := normalize.Kana(payerName)
	tier, hits := m.find(name)
	switch {
	case len(hits) == 0:
		return Result{Decision: Hold, Reason: ReasonNoMatch}
	case len(hits) > 1:
		return Result{Decision: Hold, Reason: ReasonAmbiguous, Tier: tier, Candidates: hits}
	}

	c := hits[0]
	result := Result{Customer: c, Tier: tier, Difference: c.Balance - amount}
	switch {
	case tier == TierPrefix:
		result.Decision, result.Reason = Hold, ReasonPrefix
	case amount <= 0:
		result.Decision, result.Reason = Hold, ReasonNoAmount
	case c.Balance <= 0:
		result.Decision, result.Reason = Hold, ReasonNoBalance
	case amount == c.Balance:
		result.Decision = Register
	case amount < c.Balance && m.fees[c.Balance-amount]:
		result.Decision, result.Fee = Register, c.Balance-amount
	case amount < c.Balance:
		result.Decision, result.Reason = Hold, ReasonShort
	default:
		result.Decision, result.Reason = Hold, ReasonOver
	}
	return result
}

// find は、正規化した名前に当たる請求先を、強い段から順に探す。当たった段と、その段の請求先（Id の順）を返す。
func (m *Matcher) find(name string) (Tier, []*Customer) {
	if name == "" {
		return TierNone, nil
	}
	steps := []struct {
		tier  Tier
		match func(i int) bool
	}{
		{TierAlias, func(i int) bool {
			for _, a := range m.aliases[i] {
				if a == name {
					return true
				}
			}
			return false
		}},
		{TierExact, func(i int) bool { return m.names[i] != "" && m.names[i] == name }},
		{TierPrefix, func(i int) bool { return prefixMatch(m.names[i], name) }},
	}
	for _, step := range steps {
		var hits []*Customer
		for i, c := range m.customers {
			if step.match(i) {
				hits = append(hits, c)
			}
		}
		if len(hits) > 0 {
			sort.Slice(hits, func(a, b int) bool { return hits[a].ID < hits[b].ID })
			return step.tier, hits
		}
	}
	return TierNone, nil
}

// prefixMatch は、どちらかの名前がもう一方の前方に一致するか（銀行側で名前が切れる、支店名などが付く場合を想定）。
// 短いほうの名前が minPrefixRunes 文字未満なら、一致とみなさない。
func prefixMatch(customer, payer string) bool {
	if customer == "" || payer == "" {
		return false
	}
	short, long := customer, payer
	if len([]rune(short)) > len([]rune(long)) {
		short, long = long, short
	}
	if len([]rune(short)) < minPrefixRunes {
		return false
	}
	return strings.HasPrefix(long, short)
}
