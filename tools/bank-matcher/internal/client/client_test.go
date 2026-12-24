package client

import (
	"context"
	"encoding/json"
	"errors"
	"net/http"
	"net/http/httptest"
	"strings"
	"sync/atomic"
	"testing"
	"time"
)

// newClient は、待たないクライアントを作る。待ち時間は waits に記録する。
func newClient(url string, waits *[]time.Duration) *Client {
	return &Client{
		BaseURL: url, Token: "bcs_test",
		Sleep: func(_ context.Context, d time.Duration) error {
			*waits = append(*waits, d)
			return nil
		},
	}
}

func problem(w http.ResponseWriter, status int, title, detail string) {
	w.Header().Set("Content-Type", "application/problem+json")
	w.WriteHeader(status)
	_ = json.NewEncoder(w).Encode(map[string]any{"title": title, "detail": detail, "status": status})
}

// 参照 API は、Bearer のトークンを付けて呼び、JSON を読む。
func TestReferenceCalls(t *testing.T) {
	srv := httptest.NewServer(http.HandlerFunc(func(w http.ResponseWriter, r *http.Request) {
		if r.Header.Get("Authorization") != "Bearer bcs_test" {
			problem(w, 401, "認証", "トークンがありません")
			return
		}
		switch r.URL.Path {
		case "/api/billing-customers":
			_, _ = w.Write([]byte(`[{"id":1,"code":"C1","name":"A","nameKana":"ｱ","aliases":["ｱｲ"],"balance":1000}]`))
		case "/api/bank-accounts":
			_, _ = w.Write([]byte(`[{"id":7,"code":"B1","bankCode":"0005","branchCode":"001","depositType":1,"accountNumber":"1234567"}]`))
		case "/api/receipt-categories":
			_, _ = w.Write([]byte(`[{"id":3,"code":"01","name":"振込","behavior":12}]`))
		default:
			http.NotFound(w, r)
		}
	}))
	defer srv.Close()
	var waits []time.Duration
	c := newClient(srv.URL+"/", &waits) // 末尾の / があっても呼べる

	customers, err := c.Customers(context.Background())
	if err != nil || len(customers) != 1 || customers[0].Balance != 1000 || customers[0].Aliases[0] != "ｱｲ" {
		t.Fatalf("請求先: %v %+v", err, customers)
	}
	accounts, err := c.BankAccounts(context.Background())
	if err != nil || accounts[0].ID != 7 || accounts[0].DepositType != 1 || accounts[0].BranchCode != "001" {
		t.Fatalf("口座: %v %+v", err, accounts)
	}
	categories, err := c.Categories(context.Background())
	if err != nil || categories[0].Behavior != BehaviorBankTransfer {
		t.Fatalf("区分: %v %+v", err, categories)
	}
	if len(waits) != 0 {
		t.Errorf("成功したのに待ちました: %v", waits)
	}
}

// 登録は、本文を JSON で送り、201 と 200（登録済み）を読み分ける。
func TestRegisterSendsBodyAndReadsResult(t *testing.T) {
	var got ReceiptRequest
	srv := httptest.NewServer(http.HandlerFunc(func(w http.ResponseWriter, r *http.Request) {
		if r.Method != http.MethodPost || r.Header.Get("Content-Type") != "application/json" {
			t.Errorf("メソッドまたは Content-Type が違います: %s %s", r.Method, r.Header.Get("Content-Type"))
		}
		_ = json.NewDecoder(r.Body).Decode(&got)
		_, _ = w.Write([]byte(`{"id":5,"receiptNumber":"R-0005","alreadyRegistered":true}`))
	}))
	defer srv.Close()
	var waits []time.Duration
	account := 9
	out, err := newClient(srv.URL, &waits).Register(context.Background(), ReceiptRequest{
		SubmissionToken: "tok", CustomerID: 1, ReceiptDate: "2026-12-22",
		Lines: []ReceiptLine{{LineCategoryID: 3, Amount: 1000, BankAccountID: &account}},
	})
	if err != nil || !out.AlreadyRegistered || out.ReceiptNumber != "R-0005" {
		t.Fatalf("結果: %v %+v", err, out)
	}
	if got.SubmissionToken != "tok" || got.Lines[0].Amount != 1000 || *got.Lines[0].BankAccountID != 9 {
		t.Errorf("本文が正しく送られていません: %+v", got)
	}
}

// 一時的な失敗は、待ちを倍にして再試行し、成功すれば結果を返す。
func TestRetriesTemporaryFailuresWithDoublingWait(t *testing.T) {
	var calls atomic.Int32
	srv := httptest.NewServer(http.HandlerFunc(func(w http.ResponseWriter, _ *http.Request) {
		if calls.Add(1) < 4 {
			problem(w, http.StatusServiceUnavailable, "混み合っています", "")
			return
		}
		_, _ = w.Write([]byte(`{"id":1,"alreadyDeposited":false}`))
	}))
	defer srv.Close()
	var waits []time.Duration

	out, err := newClient(srv.URL, &waits).Deposit(context.Background(), DepositRequest{SubmissionToken: "t"})

	if err != nil || out.ID != 1 {
		t.Fatalf("結果: %v %+v", err, out)
	}
	if calls.Load() != 4 || len(waits) != 3 || waits[0] != time.Second || waits[1] != 2*time.Second || waits[2] != 4*time.Second {
		t.Errorf("呼び出し %d 回、待ち %v（1・2・4 秒の3回のはず）", calls.Load(), waits)
	}
}

// 再試行の回数を使い切ったら、最後のエラーを返す。
func TestGivesUpAfterBackoffsAreExhausted(t *testing.T) {
	var calls atomic.Int32
	srv := httptest.NewServer(http.HandlerFunc(func(w http.ResponseWriter, _ *http.Request) {
		calls.Add(1)
		problem(w, http.StatusInternalServerError, "想定外のエラー", "")
	}))
	defer srv.Close()
	var waits []time.Duration

	_, err := newClient(srv.URL, &waits).Customers(context.Background())

	var apiErr *APIError
	if !errors.As(err, &apiErr) || apiErr.Status != 500 || calls.Load() != 4 {
		t.Errorf("err=%v, 呼び出し %d 回（最初の1回＋再試行3回のはず）", err, calls.Load())
	}
}

// 再試行しても同じ結果になるエラーは、再試行しない。
func TestDoesNotRetryClientErrors(t *testing.T) {
	for _, status := range []int{400, 401, 403, 404, 409} {
		var calls atomic.Int32
		srv := httptest.NewServer(http.HandlerFunc(func(w http.ResponseWriter, _ *http.Request) {
			calls.Add(1)
			problem(w, status, "題名", "詳細な理由")
		}))
		var waits []time.Duration

		_, err := newClient(srv.URL, &waits).Register(context.Background(), ReceiptRequest{})
		srv.Close()

		var apiErr *APIError
		if !errors.As(err, &apiErr) || apiErr.Status != status || apiErr.Detail != "詳細な理由" {
			t.Errorf("%d: err=%v", status, err)
		}
		if calls.Load() != 1 || len(waits) != 0 {
			t.Errorf("%d: 呼び出し %d 回、待ち %v（再試行しないはず）", status, calls.Load(), waits)
		}
		if got := IsAuth(err); got != (status == 401 || status == 403) {
			t.Errorf("%d: IsAuth=%v", status, got)
		}
		if !strings.Contains(err.Error(), "詳細な理由") {
			t.Errorf("エラーの文字に詳細がありません: %v", err)
		}
	}
}

// failingTransport は、いつもつながらない通信（待たずに失敗させるための差し替え）。
type failingTransport struct{}

// RoundTrip は、必ず失敗する。
func (failingTransport) RoundTrip(*http.Request) (*http.Response, error) {
	return nil, errors.New("connection refused")
}

// つながらないときも再試行し、使い切ったらエラーにする。
func TestRetriesConnectionFailure(t *testing.T) {
	var waits []time.Duration
	c := newClient("http://localhost.invalid", &waits)
	c.HTTP = &http.Client{Transport: failingTransport{}}

	_, err := c.BankAccounts(context.Background())

	if err == nil || len(waits) != 3 || !strings.Contains(err.Error(), "接続できません") {
		t.Errorf("err=%v, 待ち %v", err, waits)
	}
}

// 成功の応答が JSON でなければ、再試行せずにエラーにする。
func TestInvalidJSONIsNotRetried(t *testing.T) {
	var calls atomic.Int32
	srv := httptest.NewServer(http.HandlerFunc(func(w http.ResponseWriter, _ *http.Request) {
		calls.Add(1)
		_, _ = w.Write([]byte("<html>"))
	}))
	defer srv.Close()
	var waits []time.Duration

	_, err := newClient(srv.URL, &waits).Customers(context.Background())

	if err == nil || calls.Load() != 1 {
		t.Errorf("err=%v, 呼び出し %d 回", err, calls.Load())
	}
}

// キャンセルされたら、再試行を続けない。
func TestStopsRetryingWhenCancelled(t *testing.T) {
	ctx, cancel := context.WithCancel(context.Background())
	var calls atomic.Int32
	srv := httptest.NewServer(http.HandlerFunc(func(w http.ResponseWriter, _ *http.Request) {
		calls.Add(1)
		cancel()
		problem(w, 503, "混み合っています", "")
	}))
	defer srv.Close()
	var waits []time.Duration

	_, err := newClient(srv.URL, &waits).Customers(ctx)

	if err == nil || calls.Load() != 1 {
		t.Errorf("err=%v, 呼び出し %d 回（キャンセル後は再試行しないはず）", err, calls.Load())
	}
}

// 実際に待つ処理は、キャンセルですぐ戻る。
func TestSleepReturnsOnCancel(t *testing.T) {
	ctx, cancel := context.WithCancel(context.Background())
	cancel()
	start := time.Now()
	err := (&Client{}).sleep(ctx, time.Minute)
	if !errors.Is(err, context.Canceled) || time.Since(start) > time.Second {
		t.Errorf("err=%v, 待ち %v", err, time.Since(start))
	}
}

// 入力の検査のエラー（項目ごとの理由）も、エラーの文字に含める。
func TestValidationErrorsAreIncludedInMessage(t *testing.T) {
	srv := httptest.NewServer(http.HandlerFunc(func(w http.ResponseWriter, _ *http.Request) {
		w.Header().Set("Content-Type", "application/problem+json")
		w.WriteHeader(400)
		_, _ = w.Write([]byte(`{"title":"One or more validation errors occurred.","status":400,"errors":{"normalizedName":["正規化した振込人名を指定してください。"],"source":["取込元は100文字以内で指定してください。"]}}`))
	}))
	defer srv.Close()
	var waits []time.Duration

	_, err := newClient(srv.URL, &waits).Deposit(context.Background(), DepositRequest{})

	for _, want := range []string{"400", "normalizedName: 正規化した振込人名を指定してください。", "source: 取込元は100文字以内"} {
		if err == nil || !strings.Contains(err.Error(), want) {
			t.Errorf("エラーの文字に %q がありません: %v", want, err)
		}
	}
}

// リダイレクトはたどらず、移動先つきのエラーにする（再試行もしない）。
func TestRedirectIsNotFollowed(t *testing.T) {
	var calls atomic.Int32
	srv := httptest.NewServer(http.HandlerFunc(func(w http.ResponseWriter, r *http.Request) {
		calls.Add(1)
		http.Redirect(w, r, "https://elsewhere.example/api", http.StatusMovedPermanently)
	}))
	defer srv.Close()
	var waits []time.Duration

	_, err := newClient(srv.URL, &waits).Customers(context.Background())

	if err == nil || calls.Load() != 1 || len(waits) != 0 || !strings.Contains(err.Error(), "elsewhere.example") {
		t.Errorf("err=%v 呼び出し %d 回", err, calls.Load())
	}
}

// 権限の確認（GET /api/me）。
func TestMeAndCanEdit(t *testing.T) {
	srv := httptest.NewServer(http.HandlerFunc(func(w http.ResponseWriter, _ *http.Request) {
		_, _ = w.Write([]byte(`{"name":"bank-matcher","permissions":[{"feature":9,"name":"請求","view":true,"edit":false,"cancel":false},{"feature":10,"name":"入金","view":true,"edit":true,"cancel":false}]}`))
	}))
	defer srv.Close()
	var waits []time.Duration

	me, err := newClient(srv.URL, &waits).Me(context.Background())

	if err != nil || me.Name != "bank-matcher" || !me.CanEdit(FeatureReceipts) || me.CanEdit(FeatureInvoices) || me.CanEdit(99) {
		t.Errorf("me=%+v err=%v", me, err)
	}
}

// 再試行の待ち時間は、最初の待ちを倍にした3回分。
func TestBackoffsDouble(t *testing.T) {
	got := Backoffs(time.Millisecond)
	if len(got) != 3 || got[0] != time.Millisecond || got[1] != 2*time.Millisecond || got[2] != 4*time.Millisecond {
		t.Errorf("got %v", got)
	}
}
