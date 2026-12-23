// Package normalize は、振込人名（銀行の明細）と得意先の名称カナを、比べられる形にそろえる。
//
// 銀行の明細は半角カナで、小さい文字（ャ・ュ・ョ・ッ）も大きい文字で書かれ、長音は「-」、
// 法人格は「ｶ)」「(ｶ」のように略される。得意先マスタの名称カナは全角カナなので、
// 両方を同じ規則でそろえてから比べる。
package normalize

import (
	"regexp"
	"strings"
	"unicode"
)

// halfKana は、半角カナ（U+FF66〜U+FF9D）を、同じ順で全角にした文字列。
const halfKana = "ヲァィゥェォャュョッーアイウエオカキクケコサシスセソタチツテトナニヌネノハヒフヘホマミムメモヤユヨラリルレロワン"

// halfKanaRunes は、halfKana を文字の配列にしたもの（添え字は U+FF66 からの差）。
var halfKanaRunes = []rune(halfKana)

const (
	// halfVoiced は、半角の濁点。
	halfVoiced = 0xFF9E
	// halfSemiVoiced は、半角の半濁点。
	halfSemiVoiced = 0xFF9F
	// voicedBases は、濁点を付けられる全角カナ（次の文字が濁音になる）。
	voicedBases = "カキクケコサシスセソタチツテトハヒフヘホ"
	// semiVoicedBases は、半濁点を付けられる全角カナ。
	semiVoicedBases = "ハヒフヘホ"
)

// smallToLarge は、小さい全角カナを大きい文字にそろえる対応表。
var smallToLarge = map[rune]rune{
	'ァ': 'ア', 'ィ': 'イ', 'ゥ': 'ウ', 'ェ': 'エ', 'ォ': 'オ',
	'ッ': 'ツ', 'ャ': 'ヤ', 'ュ': 'ユ', 'ョ': 'ヨ', 'ヮ': 'ワ',
}

// legalTokens は、全銀の略語で、括弧に入れて法人格を表すもの（カ=株式会社、ユ=有限会社、ド=合同会社 など）。
const legalTokens = "カ|ユ|ド|イ|シヤ|ザイ|ガク"

var (
	// legalWords は、略さずにカナで書かれた法人格。名前のどこにあっても取り除く。
	legalWords = regexp.MustCompile(`カブシキガイシヤ|ユウゲンガイシヤ|ゴウドウガイシヤ|ゴウシガイシヤ|ゴウメイガイシヤ`)
	// legalParen は、「(カ)」の形の略語。
	legalParen = regexp.MustCompile(`\((?:` + legalTokens + `)\)`)
	// legalPrefix は、先頭の「カ)」の形の略語。
	legalPrefix = regexp.MustCompile(`^(?:` + legalTokens + `)\)`)
	// legalSuffix は、末尾の「(カ」の形の略語。
	legalSuffix = regexp.MustCompile(`\((?:` + legalTokens + `)$`)
)

// Kana は、名前を比較用の形にそろえて返す。
//
// 次を行う。半角カナ（濁点・半濁点を含む）を全角にし、合成用の濁点・半濁点（U+3099・U+309A）も前の文字に合成する、ひらがなをカタカナにする、全角の英数字を半角にする、
// 英字を大文字にする、小さいカナを大きいカナにする、空白と長音・ハイフンを取り除く、
// 法人格の略語（「ｶ)」「(ｶ」「(ｶ)」）と「カブシキガイシヤ」などを取り除く、
// 残った括弧・記号など、カナ・数字・英大文字以外を取り除く。
// 結果が空になることもある（法人格だけの名前など）。
func Kana(s string) string {
	runes := []rune(s)
	out := make([]rune, 0, len(runes))
	for i := 0; i < len(runes); i++ {
		r := runes[i]
		switch {
		case r >= 0xFF66 && r <= 0xFF9D:
			full := halfKanaRunes[r-0xFF66]
			if i+1 < len(runes) {
				switch runes[i+1] {
				case halfVoiced:
					if v, ok := voiced(full); ok {
						full = v
						i++
					}
				case halfSemiVoiced:
					if strings.ContainsRune(semiVoicedBases, full) {
						full++
						full++
						i++
					}
				}
			}
			out = append(out, full)
		case r == halfVoiced || r == halfSemiVoiced || r == 0x3099 || r == 0x309A || r == 0x309B || r == 0x309C:
			// 前の文字に付く濁点・半濁点（半角、合成用、単独の全角）。付けられる文字がなければ捨てる。
			if len(out) > 0 {
				if r == halfVoiced || r == 0x3099 || r == 0x309B {
					if v, ok := voiced(out[len(out)-1]); ok {
						out[len(out)-1] = v
					}
				} else if strings.ContainsRune(semiVoicedBases, out[len(out)-1]) {
					out[len(out)-1] += 2
				}
			}
		case r >= 0x3041 && r <= 0x3096:
			out = append(out, r+0x60) // ひらがな → カタカナ
		case r >= 0xFF01 && r <= 0xFF5E:
			out = append(out, r-0xFEE0) // 全角の ASCII → 半角
		default:
			out = append(out, r)
		}
	}

	var b strings.Builder
	for _, r := range out {
		if large, ok := smallToLarge[r]; ok {
			r = large
		}
		if unicode.IsSpace(r) || r == 'ー' || isHyphen(r) {
			continue
		}
		b.WriteRune(unicode.ToUpper(r))
	}

	name := legalWords.ReplaceAllString(b.String(), "")
	name = legalParen.ReplaceAllString(name, "")
	name = legalPrefix.ReplaceAllString(name, "")
	name = legalSuffix.ReplaceAllString(name, "")
	return keepSearchable(name)
}

// voiced は、全角カナに濁点を付けた文字を返す。付けられない文字なら ok は false。
func voiced(r rune) (rune, bool) {
	if r == 'ウ' {
		return 'ヴ', true
	}
	if strings.ContainsRune(voicedBases, r) {
		return r + 1, true
	}
	return r, false
}

// isHyphen は、ハイフン・マイナスの類（長音の代わりに使われる）か。
func isHyphen(r rune) bool {
	switch r {
	case '-', '‐', '‑', '‒', '–', '—', '―', '−', '─':
		return true
	}
	return false
}

// keepSearchable は、カナ・数字・英大文字だけを残す。
func keepSearchable(s string) string {
	var b strings.Builder
	for _, r := range s {
		switch {
		case r >= 0x30A1 && r <= 0x30FA, r == 'ヴ':
			b.WriteRune(r)
		case r >= '0' && r <= '9', r >= 'A' && r <= 'Z':
			b.WriteRune(r)
		}
	}
	return b.String()
}
