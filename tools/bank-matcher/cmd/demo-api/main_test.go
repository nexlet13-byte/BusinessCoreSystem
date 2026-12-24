package main

import (
	"bytes"
	"io"
	"net/http"
	"net/http/httptest"
	"strings"
	"testing"

	"github.com/nexlet13-byte/BusinessCoreSystem/tools/bank-matcher/internal/matcher"
)

func do(t *testing.T, h http.Handler, method, path, token, body string) *httptest.ResponseRecorder {
	t.Helper()
	req := httptest.NewRequest(method, path, strings.NewReader(body))
	if token != "" {
		req.Header.Set("Authorization", "Bearer "+token)
	}
	rec := httptest.NewRecorder()
	h.ServeHTTP(rec, req)
	return rec
}

// トークンがなければ 401、あれば参照できる。
func TestAuthAndReference(t *testing.T) {
	h := newServer([]matcher.Customer{{ID: 1, Code: "C1"}}, io.Discard)
	if rec := do(t, h, "GET", "/api/billing-customers", "", ""); rec.Code != http.StatusUnauthorized {
		t.Errorf("トークンなし = %d", rec.Code)
	}
	if rec := do(t, h, "GET", "/api/billing-customers", demoToken, ""); rec.Code != 200 || !strings.Contains(rec.Body.String(), "C1") {
		t.Errorf("請求先 = %d %s", rec.Code, rec.Body.String())
	}
	for _, path := range []string{"/api/bank-accounts", "/api/receipt-categories"} {
		if rec := do(t, h, "GET", path, demoToken, ""); rec.Code != 200 {
			t.Errorf("%s = %d", path, rec.Code)
		}
	}
}

// 同じ送信番号の2回目は 200（済み）。送信番号がなければ 400。
func TestPostIsIdempotentBySubmissionToken(t *testing.T) {
	var log bytes.Buffer
	h := newServer(nil, &log)
	body := `{"submissionToken":"aaa"}`
	first := do(t, h, "POST", "/api/receipts", demoToken, body)
	second := do(t, h, "POST", "/api/receipts", demoToken, body)
	if first.Code != 201 || second.Code != 200 || !strings.Contains(second.Body.String(), `"alreadyRegistered":true`) {
		t.Errorf("登録 = %d / %d %s", first.Code, second.Code, second.Body.String())
	}
	if rec := do(t, h, "POST", "/api/unmatched-receipts", demoToken, `{"submissionToken":"bbb"}`); rec.Code != 201 || !strings.Contains(rec.Body.String(), `"alreadyDeposited":false`) {
		t.Errorf("預け = %d %s", rec.Code, rec.Body.String())
	}
	if rec := do(t, h, "POST", "/api/receipts", demoToken, `{}`); rec.Code != 400 {
		t.Errorf("送信番号なし = %d", rec.Code)
	}
	if rec := do(t, h, "POST", "/api/receipts", demoToken, `{`); rec.Code != 400 {
		t.Errorf("壊れた本文 = %d", rec.Code)
	}
	if !strings.Contains(log.String(), "新規") || !strings.Contains(log.String(), "済み") {
		t.Errorf("ログ: %s", log.String())
	}
}

// 本体と同じく、登録した分は入金残から引かれ、登録済みの送信番号を預けると「登録済み」が返る（預けない）。
func TestRegisteredReceiptReducesBalanceAndBlocksDeposit(t *testing.T) {
	h := newServer([]matcher.Customer{{ID: 1, Code: "C1", Balance: 1000}}, io.Discard)
	do(t, h, "POST", "/api/receipts", demoToken, `{"submissionToken":"t1","customerId":1,"lines":[{"amount":990},{"amount":10}]}`)

	list := do(t, h, "GET", "/api/billing-customers", demoToken, "")
	deposit := do(t, h, "POST", "/api/unmatched-receipts", demoToken, `{"submissionToken":"t1"}`)

	if !strings.Contains(list.Body.String(), `"balance":0`) {
		t.Errorf("入金残が減っていません: %s", list.Body.String())
	}
	if deposit.Code != 200 || !strings.Contains(deposit.Body.String(), `"alreadyRegistered":true`) || !strings.Contains(deposit.Body.String(), "R-0001") {
		t.Errorf("預け = %d %s", deposit.Code, deposit.Body.String())
	}
}

// 権限の確認の入口がある。
func TestMe(t *testing.T) {
	h := newServer(nil, io.Discard)
	if rec := do(t, h, "GET", "/api/me", demoToken, ""); rec.Code != 200 || !strings.Contains(rec.Body.String(), `"edit":true`) {
		t.Errorf("me = %d %s", rec.Code, rec.Body.String())
	}
}
