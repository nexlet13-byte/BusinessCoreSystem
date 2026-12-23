package main

import (
	"bytes"
	"encoding/json"
	"os"
	"path/filepath"
	"strings"
	"testing"

	"github.com/nexlet13-byte/BusinessCoreSystem/tools/bank-matcher/internal/report"
	"github.com/nexlet13-byte/BusinessCoreSystem/tools/bank-matcher/internal/zengin"
)

const customersJSON = `[
  {"id": 1, "code": "C0001", "name": "みなと食品", "nameKana": "ミナトショクヒン", "balance": 1100000},
  {"id": 2, "code": "C0002", "name": "さくら物産", "nameKana": "サクラブッサン", "aliases": ["ｻｸﾗﾎｰﾙﾃﾞｲﾝｸﾞｽ"], "balance": 550000}
]`

// write は、テスト用のファイルを一時のフォルダに書いて、そのパスを返す。
func write(t *testing.T, name string, data []byte) string {
	t.Helper()
	path := filepath.Join(t.TempDir(), name)
	if err := os.WriteFile(path, data, 0o644); err != nil {
		t.Fatal(err)
	}
	return path
}

// statement は、入金明細（1口座）のファイルの内容を作る。
func statement(fill func(b *zengin.Builder)) []byte {
	b := zengin.NewBuilder(zengin.MUFG)
	b.Header("081223", "001", zengin.DepositOrdinary, "0001234567", "ｷｶﾝ")
	fill(b)
	return b.Trailer().End().Bytes(true)
}

func TestRunSuccess(t *testing.T) {
	file := write(t, "in.txt", statement(func(b *zengin.Builder) {
		b.Data("22000001", "081222", "081222", true, "11", 1100000, "ｶ)ﾐﾅﾄｼﾖｸﾋﾝ")
		b.Data("22000002", "081222", "081222", true, "11", 549890, "ｻｸﾗﾎｰﾙﾃﾞｲﾝｸﾞｽ")
		b.Data("22000003", "081222", "081222", true, "11", 1, "ﾌﾒｲ")
	}))
	customers := write(t, "customers.json", []byte(customersJSON))

	var out, errOut bytes.Buffer
	if code := run([]string{"--file", file, "--customers", customers}, &out, &errOut); code != 0 {
		t.Fatalf("終了コード = %d\n%s%s", code, out.String(), errOut.String())
	}
	for _, want := range []string{"C0001", "手数料 110円を差し引き", "[振込名義]", "請求先を特定できません", "登録（予定） 2件、未消込に預ける 1件"} {
		if !strings.Contains(out.String(), want) {
			t.Errorf("出力に %q がない:\n%s", want, out.String())
		}
	}
}

func TestRunJSON(t *testing.T) {
	file := write(t, "in.txt", statement(func(b *zengin.Builder) {
		b.Data("22000001", "081222", "081222", true, "11", 1100000, "ｶ)ﾐﾅﾄｼﾖｸﾋﾝ")
	}))
	customers := write(t, "customers.json", []byte(customersJSON))
	var out, errOut bytes.Buffer
	if code := run([]string{"--file", file, "--customers", customers, "--json"}, &out, &errOut); code != 0 {
		t.Fatalf("終了コード = %d: %s", code, errOut.String())
	}
	var rep report.Report
	if err := json.Unmarshal(out.Bytes(), &rep); err != nil {
		t.Fatalf("JSON を読めない: %v\n%s", err, out.String())
	}
	if rep.Accounts[0].Entries[0].CustomerCode != "C0001" {
		t.Errorf("%+v", rep.Accounts[0].Entries[0])
	}
}

func TestRunExitCodes(t *testing.T) {
	customers := write(t, "customers.json", []byte(customersJSON))
	broken := statement(func(b *zengin.Builder) {
		b.Data("22000001", "081222", "081222", true, "11", 1100000, "ｶ)ﾐﾅﾄｼﾖｸﾋﾝ")
	})
	badLine := bytes.Replace(broken, []byte("000001100000"), []byte("00000110ABCD"), 1) // 金額を数字でなくする
	if bytes.Equal(badLine, broken) {
		t.Fatal("壊せなかった")
	}
	tests := []struct {
		name string
		args func() []string
		want int
	}{
		{"読めない行があると1", func() []string {
			return []string{"--file", write(t, "a.txt", badLine), "--customers", customers}
		}, 1},
		{"エンドがないと2", func() []string {
			return []string{"--file", write(t, "b.txt", broken[:len(broken)-202]), "--customers", customers}
		}, 2},
		{"ファイルがないと2", func() []string { return []string{"--file", "no-such-file", "--customers", customers} }, 2},
		{"請求先の一覧がないと2", func() []string {
			return []string{"--file", write(t, "c.txt", broken), "--customers", "no-such-file"}
		}, 2},
		{"請求先の一覧が壊れていると2", func() []string {
			return []string{"--file", write(t, "d.txt", broken), "--customers", write(t, "bad.json", []byte("{"))}
		}, 2},
		{"引数がないと2", func() []string { return nil }, 2},
		{"手数料の指定が正しくないと2", func() []string {
			return []string{"--file", write(t, "e.txt", broken), "--customers", customers, "--fees", "abc"}
		}, 2},
		{"登録は未実装なので --dry-run=false は2", func() []string {
			return []string{"--file", write(t, "f.txt", broken), "--customers", customers, "--dry-run=false"}
		}, 2},
		{"200バイトの倍数でないファイルは2", func() []string {
			return []string{"--file", write(t, "g.txt", bytes.Repeat([]byte{'1'}, 250)), "--customers", customers}
		}, 2},
	}
	for _, tt := range tests {
		t.Run(tt.name, func(t *testing.T) {
			var out, errOut bytes.Buffer
			if got := run(tt.args(), &out, &errOut); got != tt.want {
				t.Errorf("終了コード = %d, want %d\n%s%s", got, tt.want, out.String(), errOut.String())
			}
		})
	}
}

func TestParseFees(t *testing.T) {
	got, err := parseFees(" 110, 165 ,,220")
	if err != nil || len(got) != 3 || got[2] != 220 {
		t.Errorf("got %v, err %v", got, err)
	}
	for _, bad := range []string{"0", "-5", "1.5"} {
		if _, err := parseFees(bad); err == nil {
			t.Errorf("%q を受け入れた", bad)
		}
	}
	if joinFees([]int64{110, 165}) != "110,165" {
		t.Error("joinFees")
	}
}
