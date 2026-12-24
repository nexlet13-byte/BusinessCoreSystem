package main

import (
	"bytes"
	"encoding/json"
	"fmt"
	"net/http"
	"net/http/httptest"
	"os"
	"path/filepath"
	"strings"
	"sync"
	"testing"

	"github.com/nexlet13-byte/BusinessCoreSystem/tools/bank-matcher/internal/matcher"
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
		{"--commit は本体の URL が要るので2", func() []string {
			return []string{"--file", write(t, "f.txt", broken), "--customers", customers, "--commit"}
		}, 2},
		{"請求先の一覧と本体の URL を両方指定すると2", func() []string {
			return []string{"--file", write(t, "h.txt", broken), "--customers", customers, "--api-url", "http://localhost"}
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

// fakeServer は、本体の入金の API の擬似の受け口。本体と同じように、登録した分だけ請求先の入金残を減らし、
// 同じ送信番号の登録・預けの2回目は 200（済み）を返す。入金として登録済みの送信番号を預けると、200（登録済み）を返す。
type fakeServer struct {
	mu         sync.Mutex
	registered []map[string]any
	deposited  []map[string]any
	// receipts、deposits は、送信番号ごとの記録（入金番号、預けの Id）。
	receipts map[string]string
	deposits map[string]int
	// paid は、請求先ごとに登録した入金の合計（入金残から引く）。
	paid map[int]int64
	// failToken が空でなければ、その送信番号の POST は 400 にする。
	failToken string
	// unavailable が 0 より大きいと、その回数だけ、すべての要求を 503 で失敗させる（再試行の確認）。
	unavailable int
	// failAfterCommit が true だと、登録を記録したあとで、1回だけ 503 を返す（応答が届かなかった場合。再試行しても1件のままになるか）。
	failAfterCommit bool
	// downPost が true だと、登録・預けの POST を 503 にする（本体が落ちている場合）。postCalls は、その POST の回数。
	downPost  bool
	postCalls int
	// forbidPost が true だと、登録・預けの POST を 403 にする（確認では権限があるのに、書き込みで拒否された場合）。
	forbidPost bool
	// noEdit が true だと、入金の「登録」の権限がないトークンとして振る舞う。
	noEdit bool
}

// newFakeServer は、擬似の受け口を作る。
func newFakeServer() *fakeServer {
	return &fakeServer{receipts: map[string]string{}, deposits: map[string]int{}, paid: map[int]int64{}}
}

// handler は、擬似の受け口を返す。
func (f *fakeServer) handler(t *testing.T) http.Handler {
	return http.HandlerFunc(func(w http.ResponseWriter, r *http.Request) {
		f.mu.Lock()
		defer f.mu.Unlock()
		if r.Header.Get("Authorization") != "Bearer bcs_secret" {
			http.Error(w, `{"title":"認証","detail":"トークンが正しくありません"}`, http.StatusUnauthorized)
			return
		}
		if f.unavailable > 0 {
			f.unavailable--
			http.Error(w, `{"title":"混み合っています"}`, http.StatusServiceUnavailable)
			return
		}
		switch r.URL.Path {
		case "/api/me":
			_, _ = fmt.Fprintf(w, `{"name":"テスト","permissions":[{"feature":10,"view":true,"edit":%t,"cancel":false}]}`, !f.noEdit)
		case "/api/billing-customers":
			var customers []matcher.Customer
			_ = json.Unmarshal([]byte(customersJSON), &customers)
			for i := range customers {
				customers[i].Balance -= f.paid[customers[i].ID]
			}
			writeJSON(w, true, customers)
		case "/api/bank-accounts":
			_, _ = w.Write([]byte(`[{"id":11,"code":"B1","bankCode":"0005","branchCode":"001","depositType":1,"accountNumber":"1234567"}]`))
		case "/api/receipt-categories":
			_, _ = w.Write([]byte(`[{"id":3,"code":"01","name":"振込","behavior":12},{"id":9,"code":"07","name":"手数料","behavior":17}]`))
		case "/api/receipts", "/api/unmatched-receipts":
			if f.downPost {
				f.postCalls++
				http.Error(w, `{"title":"停止しています"}`, http.StatusServiceUnavailable)
				return
			}
			if f.forbidPost {
				http.Error(w, `{"title":"権限がありません。"}`, http.StatusForbidden)
				return
			}
			if r.URL.Path == "/api/receipts" {
				f.receipt(t, w, r)
			} else {
				f.deposit(t, w, r)
			}
		default:
			http.NotFound(w, r)
		}
	})
}

// body は、POST の本文を読む。
func (f *fakeServer) body(t *testing.T, r *http.Request) (map[string]any, string) {
	var body map[string]any
	if err := json.NewDecoder(r.Body).Decode(&body); err != nil {
		t.Errorf("本文を読めません: %v", err)
	}
	token, _ := body["submissionToken"].(string)
	return body, token
}

// receipt は、入金の登録を受け付ける。
func (f *fakeServer) receipt(t *testing.T, w http.ResponseWriter, r *http.Request) {
	body, token := f.body(t, r)
	if token == f.failToken {
		http.Error(w, `{"title":"入金を登録できません。","detail":"入金日が正しくありません"}`, http.StatusBadRequest)
		return
	}
	number, already := f.receipts[token]
	if !already {
		number = fmt.Sprintf("R-%04d", len(f.receipts)+1)
		f.receipts[token] = number
		f.registered = append(f.registered, body)
		var total int64
		for _, l := range body["lines"].([]any) {
			total += int64(l.(map[string]any)["amount"].(float64))
		}
		f.paid[int(body["customerId"].(float64))] += total
		if f.failAfterCommit {
			f.failAfterCommit = false
			http.Error(w, `{"title":"応答できませんでした"}`, http.StatusServiceUnavailable)
			return
		}
	}
	writeJSON(w, already, map[string]any{"id": len(f.receipts), "receiptNumber": number, "alreadyRegistered": already})
}

// deposit は、未消込の入金の預けを受け付ける。
func (f *fakeServer) deposit(t *testing.T, w http.ResponseWriter, r *http.Request) {
	body, token := f.body(t, r)
	if number, registered := f.receipts[token]; registered {
		writeJSON(w, true, map[string]any{"id": nil, "alreadyDeposited": false, "alreadyRegistered": true, "receiptNumber": number})
		return
	}
	id, already := f.deposits[token]
	if !already {
		f.deposited = append(f.deposited, body)
		id = len(f.deposited)
		f.deposits[token] = id
	}
	writeJSON(w, already, map[string]any{"id": id, "alreadyDeposited": already, "alreadyRegistered": false})
}

// writeJSON は、JSON を書く（新しく作ったら 201、済みなら 200）。
func writeJSON(w http.ResponseWriter, already bool, v any) {
	w.Header().Set("Content-Type", "application/json")
	if !already {
		w.WriteHeader(http.StatusCreated)
	}
	_ = json.NewEncoder(w).Encode(v)
}

// 本体の API から請求先と口座を読み、--commit で登録と預けをする。流し直しても二重に登録しない。
func TestCommitThroughAPI(t *testing.T) {
	srv := newFakeServer()
	ts := httptest.NewServer(srv.handler(t))
	defer ts.Close()
	t.Setenv(envToken, "bcs_secret")
	file := write(t, "in.txt", statement(func(b *zengin.Builder) {
		b.Data("22000001", "081222", "081222", true, "11", 1100000, "ｶ)ﾐﾅﾄｼﾖｸﾋﾝ")   // 登録
		b.Data("22000002", "081222", "081222", true, "11", 549890, "ｻｸﾗﾎｰﾙﾃﾞｲﾝｸﾞｽ") // 手数料つきで登録（振込名義）
		b.Data("22000003", "081222", "081222", true, "11", 1, "ﾌﾒｲ")                // 預ける
	}))
	args := []string{"--file", file, "--api-url", ts.URL, "--commit", "--retry-wait", "1ms"}

	var out, errOut bytes.Buffer
	if code := run(args, &out, &errOut); code != 0 {
		t.Fatalf("終了コード = %d\n%s%s", code, out.String(), errOut.String())
	}
	if len(srv.registered) != 2 || len(srv.deposited) != 1 {
		t.Fatalf("登録 %d 件、預け %d 件", len(srv.registered), len(srv.deposited))
	}
	if lines := srv.registered[1]["lines"].([]any); len(lines) != 2 {
		t.Errorf("手数料の明細がありません: %v", srv.registered[1])
	}
	for _, want := range []string{"登録しました", "預けました", "本体への結果: 登録 2件、登録済み 0件、預けました 1件"} {
		if !strings.Contains(out.String(), want) {
			t.Errorf("出力に %q がない:\n%s", want, out.String())
		}
	}

	// 同じファイルを流し直しても、二重に登録されず、すべて「済み」になる。終了コードは 0 のまま。
	out.Reset()
	if code := run(args, &out, &errOut); code != 0 {
		t.Fatalf("流し直しの終了コード = %d\n%s%s", code, out.String(), errOut.String())
	}
	// 入金残が減っているので、2回目は「迷う」判定になる明細もあるが、登録済みの送信番号は、失敗にならず「登録済み」になる。
	if len(srv.registered) != 2 || len(srv.deposited) != 1 || !strings.Contains(out.String(), "登録済み 2件、預けました 0件、預け済み 1件") || !strings.Contains(out.String(), "失敗 0件") {
		t.Errorf("二重に登録しました（%d・%d）:\n%s", len(srv.registered), len(srv.deposited), out.String())
	}
}

// --commit がなければ、本体を読むだけで、何も書き込まない。
func TestAPIWithoutCommitWritesNothing(t *testing.T) {
	srv := newFakeServer()
	ts := httptest.NewServer(srv.handler(t))
	defer ts.Close()
	t.Setenv(envToken, "bcs_secret")
	file := write(t, "in.txt", statement(func(b *zengin.Builder) {
		b.Data("22000001", "081222", "081222", true, "11", 1100000, "ｶ)ﾐﾅﾄｼﾖｸﾋﾝ")
	}))

	var out, errOut bytes.Buffer
	if code := run([]string{"--file", file, "--api-url", ts.URL}, &out, &errOut); code != 0 {
		t.Fatalf("終了コード = %d\n%s%s", code, out.String(), errOut.String())
	}
	if len(srv.registered)+len(srv.deposited) != 0 || !strings.Contains(out.String(), "登録（予定） 1件") || strings.Contains(out.String(), "本体への結果") {
		t.Errorf("書き込みました、または報告が違います:\n%s", out.String())
	}
}

// 登録に失敗した行があれば、ほかの行は処理し、終了コードは 1。失敗の理由はレポートに出る。
func TestCommitFailureExitCodeAndReport(t *testing.T) {
	srv := newFakeServer()
	ts := httptest.NewServer(srv.handler(t))
	defer ts.Close()
	t.Setenv(envToken, "bcs_secret")
	file := write(t, "in.txt", statement(func(b *zengin.Builder) {
		b.Data("22000001", "081222", "081222", true, "11", 1100000, "ｶ)ﾐﾅﾄｼﾖｸﾋﾝ")
		b.Data("22000003", "081222", "081222", true, "11", 1, "ﾌﾒｲ")
	}))
	var preview bytes.Buffer
	if code := run([]string{"--file", file, "--api-url", ts.URL, "--json"}, &preview, &preview); code != 0 {
		t.Fatalf("事前の確認が失敗: %s", preview.String())
	}
	var rep report.Report
	if err := json.Unmarshal(preview.Bytes(), &rep); err != nil {
		t.Fatal(err)
	}
	srv.failToken = rep.Accounts[0].Entries[0].SubmissionToken

	var out, errOut bytes.Buffer
	code := run([]string{"--file", file, "--api-url", ts.URL, "--commit", "--retry-wait", "1ms"}, &out, &errOut)

	if code != 1 || len(srv.deposited) != 1 || !strings.Contains(out.String(), "失敗：本体がエラーを返しました（400）") || !strings.Contains(out.String(), "入金日が正しくありません") {
		t.Errorf("終了コード %d、預け %d 件\n%s", code, len(srv.deposited), out.String())
	}
}

// 一時的な失敗は、再試行して成功する。
func TestCommitRetriesTemporaryFailure(t *testing.T) {
	srv := func() *fakeServer { s := newFakeServer(); s.unavailable = 2; return s }()
	ts := httptest.NewServer(srv.handler(t))
	defer ts.Close()
	t.Setenv(envToken, "bcs_secret")
	file := write(t, "in.txt", statement(func(b *zengin.Builder) {
		b.Data("22000001", "081222", "081222", true, "11", 1100000, "ｶ)ﾐﾅﾄｼﾖｸﾋﾝ")
	}))

	var out, errOut bytes.Buffer
	if code := run([]string{"--file", file, "--api-url", ts.URL, "--commit", "--retry-wait", "1ms"}, &out, &errOut); code != 0 || len(srv.registered) != 1 {
		t.Errorf("終了コード %d、登録 %d 件\n%s%s", code, len(srv.registered), out.String(), errOut.String())
	}
}

// トークンがない・違うときは、処理せずに 2。トークンは引数ではなく環境変数で受け取る。
func TestAPITokenErrors(t *testing.T) {
	srv := newFakeServer()
	ts := httptest.NewServer(srv.handler(t))
	defer ts.Close()
	file := write(t, "in.txt", statement(func(b *zengin.Builder) {
		b.Data("22000001", "081222", "081222", true, "11", 1100000, "ｶ)ﾐﾅﾄｼﾖｸﾋﾝ")
	}))
	var out, errOut bytes.Buffer

	t.Setenv(envToken, "")
	if code := run([]string{"--file", file, "--api-url", ts.URL}, &out, &errOut); code != 2 || !strings.Contains(errOut.String(), envToken) {
		t.Errorf("トークンなし: 終了コード %d\n%s", code, errOut.String())
	}
	t.Setenv(envToken, "bcs_wrong")
	errOut.Reset()
	if code := run([]string{"--file", file, "--api-url", ts.URL, "--commit", "--retry-wait", "1ms"}, &out, &errOut); code != 2 || len(srv.registered)+len(srv.deposited) != 0 {
		t.Errorf("トークンが違う: 終了コード %d\n%s", code, errOut.String())
	}
}

// 本体の口座に登録がない口座は処理せず、終了コードは 1。何も書き込まない。
func TestCommitSkipsUnknownAccount(t *testing.T) {
	srv := newFakeServer()
	ts := httptest.NewServer(srv.handler(t))
	defer ts.Close()
	t.Setenv(envToken, "bcs_secret")
	b := zengin.NewBuilder(zengin.MUFG)
	b.Header("081223", "777", zengin.DepositOrdinary, "0009999999", "ｷｶﾝ")
	b.Data("22000001", "081222", "081222", true, "11", 1100000, "ｶ)ﾐﾅﾄｼﾖｸﾋﾝ")
	file := write(t, "in.txt", b.Trailer().End().Bytes(true))

	var out, errOut bytes.Buffer
	code := run([]string{"--file", file, "--api-url", ts.URL, "--commit", "--retry-wait", "1ms"}, &out, &errOut)

	if code != 1 || len(srv.registered)+len(srv.deposited) != 0 || !strings.Contains(out.String(), "銀行口座に、この口座") {
		t.Errorf("終了コード %d\n%s", code, out.String())
	}
}

// 本体の URL は、https か、自分の PC の http（localhost など）だけを許す。トークンを平文で送らないため。
func TestValidateAPIURL(t *testing.T) {
	for _, ok := range []string{"https://example.azurewebsites.net", "https://host:8443/", "http://localhost:8099", "http://127.0.0.1:5000", "http://[::1]:5000"} {
		if err := validateAPIURL(ok); err != nil {
			t.Errorf("%q を拒否しました: %v", ok, err)
		}
	}
	for _, bad := range []string{"http://example.com", "localhost:8099", "ftp://example.com", "https://", "", "://x"} {
		if err := validateAPIURL(bad); err == nil {
			t.Errorf("%q を受け入れました", bad)
		}
	}
}

// 入金の「登録」の権限がないトークンは、書き込む前に、終了コード 2 で止める（行ごとに失敗させない）。
func TestCommitStopsBeforeWritingWithoutEditPermission(t *testing.T) {
	srv := newFakeServer()
	srv.noEdit = true
	ts := httptest.NewServer(srv.handler(t))
	defer ts.Close()
	t.Setenv(envToken, "bcs_secret")
	file := write(t, "in.txt", statement(func(b *zengin.Builder) {
		b.Data("22000001", "081222", "081222", true, "11", 1100000, "ｶ)ﾐﾅﾄｼﾖｸﾋﾝ")
	}))

	var out, errOut bytes.Buffer
	code := run([]string{"--file", file, "--api-url", ts.URL, "--commit", "--retry-wait", "1ms"}, &out, &errOut)

	if code != 2 || len(srv.registered)+len(srv.deposited) != 0 || !strings.Contains(errOut.String(), "登録」の権限") {
		t.Errorf("終了コード %d\n%s", code, errOut.String())
	}
}

// 登録は本体で確定したが、応答が届かなかった（503）ときも、再試行して「登録済み」になり、1件のまま。
func TestCommitRetryAfterServerCommittedDoesNotDuplicate(t *testing.T) {
	srv := newFakeServer()
	srv.failAfterCommit = true
	ts := httptest.NewServer(srv.handler(t))
	defer ts.Close()
	t.Setenv(envToken, "bcs_secret")
	file := write(t, "in.txt", statement(func(b *zengin.Builder) {
		b.Data("22000001", "081222", "081222", true, "11", 1100000, "ｶ)ﾐﾅﾄｼﾖｸﾋﾝ")
	}))

	var out, errOut bytes.Buffer
	code := run([]string{"--file", file, "--api-url", ts.URL, "--commit", "--retry-wait", "1ms"}, &out, &errOut)

	if code != 0 || len(srv.registered) != 1 || !strings.Contains(out.String(), "登録済み 1件") {
		t.Errorf("終了コード %d、登録 %d 件\n%s%s", code, len(srv.registered), out.String(), errOut.String())
	}
}

// リダイレクトはたどらず、原因が分かるエラーにする（POST が GET に変わったり、トークンが http に流れたりしないように）。
func TestRedirectIsReportedNotFollowed(t *testing.T) {
	ts := httptest.NewServer(http.HandlerFunc(func(w http.ResponseWriter, r *http.Request) {
		http.Redirect(w, r, "https://example.com"+r.URL.Path, http.StatusMovedPermanently)
	}))
	defer ts.Close()
	t.Setenv(envToken, "bcs_secret")
	file := write(t, "in.txt", statement(func(b *zengin.Builder) {
		b.Data("22000001", "081222", "081222", true, "11", 1100000, "ｶ)ﾐﾅﾄｼﾖｸﾋﾝ")
	}))

	var out, errOut bytes.Buffer
	code := run([]string{"--file", file, "--api-url", ts.URL, "--retry-wait", "1ms"}, &out, &errOut)

	if code != 2 || !strings.Contains(errOut.String(), "リダイレクトされました") {
		t.Errorf("終了コード %d\n%s", code, errOut.String())
	}
}

// 環境変数に本体の URL があっても、--customers を明示したときは、請求先の一覧のファイルを使う（トークンも要らない）。
func TestCustomersFlagWinsOverEnvironmentURL(t *testing.T) {
	t.Setenv(envAPIURL, "https://example.invalid")
	t.Setenv(envToken, "")
	file := write(t, "in.txt", statement(func(b *zengin.Builder) {
		b.Data("22000001", "081222", "081222", true, "11", 1100000, "ｶ)ﾐﾅﾄｼﾖｸﾋﾝ")
	}))
	customers := write(t, "customers.json", []byte(customersJSON))

	var out, errOut bytes.Buffer
	if code := run([]string{"--file", file, "--customers", customers}, &out, &errOut); code != 0 {
		t.Errorf("終了コード %d\n%s", code, errOut.String())
	}
}

// ファイルから読んだ、改行つきのトークンでも使える。
func TestTokenWhitespaceIsTrimmed(t *testing.T) {
	srv := newFakeServer()
	ts := httptest.NewServer(srv.handler(t))
	defer ts.Close()
	t.Setenv(envToken, "bcs_secret\r\n")
	file := write(t, "in.txt", statement(func(b *zengin.Builder) {
		b.Data("22000001", "081222", "081222", true, "11", 1100000, "ｶ)ﾐﾅﾄｼﾖｸﾋﾝ")
	}))

	var out, errOut bytes.Buffer
	if code := run([]string{"--file", file, "--api-url", ts.URL}, &out, &errOut); code != 0 {
		t.Errorf("終了コード %d\n%s", code, errOut.String())
	}
}

// 書き込みで認証・権限のエラーになったら、そこで止めて、終了コードは 2。残りの行は処理していないと報告する。
func TestCommitStopsWithExitCode2OnForbiddenWrite(t *testing.T) {
	srv := newFakeServer()
	srv.forbidPost = true
	ts := httptest.NewServer(srv.handler(t))
	defer ts.Close()
	t.Setenv(envToken, "bcs_secret")
	file := write(t, "in.txt", statement(func(b *zengin.Builder) {
		b.Data("22000001", "081222", "081222", true, "11", 1100000, "ｶ)ﾐﾅﾄｼﾖｸﾋﾝ")
		b.Data("22000003", "081222", "081222", true, "11", 1, "ﾌﾒｲ")
	}))

	var out, errOut bytes.Buffer
	code := run([]string{"--file", file, "--api-url", ts.URL, "--commit", "--retry-wait", "1ms"}, &out, &errOut)

	if code != 2 || !strings.Contains(out.String(), "処理していません") || !strings.Contains(out.String(), "失敗 2件") {
		t.Errorf("終了コード %d\n%s", code, out.String())
	}
}

// 書き込みで本体が使えない状態が続いたら、指定した件数で止めて、終了コードは 2。残りは呼ばずに、処理していないと報告する。
func TestCommitStopsWhenServerStaysDown(t *testing.T) {
	srv := newFakeServer()
	srv.downPost = true
	ts := httptest.NewServer(srv.handler(t))
	defer ts.Close()
	t.Setenv(envToken, "bcs_secret")
	file := write(t, "in.txt", statement(func(b *zengin.Builder) {
		b.Data("22000001", "081222", "081222", true, "11", 1100000, "ｶ)ﾐﾅﾄｼﾖｸﾋﾝ")
		b.Data("22000002", "081222", "081222", true, "11", 550000, "ｻｸﾗﾌﾞﾂｻﾝ")
		b.Data("22000003", "081222", "081222", true, "11", 330000, "ｱｵｿﾞﾗｼﾖｳｼﾞ")
		b.Data("22000004", "081222", "081222", true, "11", 1, "ﾌﾒｲ")
	}))

	var out, errOut bytes.Buffer
	code := run([]string{"--file", file, "--api-url", ts.URL, "--commit", "--retry-wait", "1ms", "--max-outage", "2"}, &out, &errOut)

	// 1件につき、最初の1回＋再試行3回＝4回。2件続いたところで止まるので、8回。
	if code != 2 || srv.postCalls != 8 || !strings.Contains(out.String(), "本体が使えない状態が 2 件続いた") {
		t.Errorf("終了コード %d, POST %d 回\n%s", code, srv.postCalls, out.String())
	}
}

// --max-outage に負の数は指定できない。
func TestNegativeMaxOutageIsRejected(t *testing.T) {
	var out, errOut bytes.Buffer
	code := run([]string{"--file", "x", "--customers", "y", "--max-outage", "-1"}, &out, &errOut)
	if code != 2 || !strings.Contains(errOut.String(), "--max-outage") {
		t.Errorf("終了コード %d: %s", code, errOut.String())
	}
}
