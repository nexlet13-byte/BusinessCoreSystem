// Package client は、本体の入金の API（/api）を呼ぶ。
//
// 認証は API トークン（Bearer）。通信の失敗やサーバーの一時的な失敗は、待ちを倍にして再試行する（既定は 1・2・4 秒）。
// 入力の誤り（400）、認証・権限の誤り（401・403）、送信番号の食い違い（409）は、再試行しても同じ結果なので再試行しない。
// 登録・預けの POST は、送信番号で二重を防ぐ（本体が2回目を登録しない）ので、再試行しても二重にならない。
package client

import (
	"bytes"
	"context"
	"encoding/json"
	"errors"
	"fmt"
	"io"
	"net/http"
	"sort"
	"strconv"
	"strings"
	"time"

	"github.com/nexlet13-byte/BusinessCoreSystem/tools/bank-matcher/internal/matcher"
)

// maxResponseBytes は、読み込む応答の大きさの上限。想定外に大きな応答でメモリを使い切らないための制限。
const maxResponseBytes = 16 << 20

// maxRetryAfter は、本体が Retry-After で求めた待ち時間のうち、待つ上限。これより長い待ちを求められたら、待たずに再試行をやめる
// （1件ごとに何分も待つと、全体では何時間にもなるため。呼び出し側が、連続した失敗として処理を止める）。
const maxRetryAfter = 60 * time.Second

// DefaultFirstWait は、再試行の最初の待ち時間の既定値。
const DefaultFirstWait = 1 * time.Second

// Backoffs は、最初の待ち時間から、待ちを倍にする3回分の再試行の待ち時間（1・2・4 秒など）を作る。
func Backoffs(first time.Duration) []time.Duration {
	return []time.Duration{first, first * 2, first * 4}
}

// defaultHTTP は、通信に使う既定のクライアント。30 秒で切れ、リダイレクトはたどらない
// （POST が GET に変わったり、https から http に下がったりして、原因の分かりにくい失敗になるため。3xx はエラーとして報告する）。
var defaultHTTP = &http.Client{
	Timeout:       30 * time.Second,
	CheckRedirect: func(*http.Request, []*http.Request) error { return http.ErrUseLastResponse },
}

// Client は、本体の API の呼び出し口。
type Client struct {
	// BaseURL は、本体の URL（例: https://example.azurewebsites.net）。
	BaseURL string
	// Token は、API トークン（bcs_ で始まる文字列）。
	Token string
	// HTTP は、通信に使うクライアント。nil なら、既定のもの（30 秒で切れ、リダイレクトはたどらない）を使う。
	HTTP *http.Client
	// Backoffs は、再試行の待ち時間。長さが再試行の回数になる。nil なら、1・2・4 秒の3回。
	Backoffs []time.Duration
	// Sleep は、待つ処理。nil なら、実際に待つ。テストで待たないために差し替える。
	Sleep func(ctx context.Context, d time.Duration) error
}

// BankAccount は、本体の自社の銀行口座（GET /api/bank-accounts）。
type BankAccount struct {
	ID            int    `json:"id"`
	Code          string `json:"code"`
	BankCode      string `json:"bankCode"`
	BranchCode    string `json:"branchCode"`
	DepositType   int    `json:"depositType"`
	AccountNumber string `json:"accountNumber"`
}

// Category は、入金の明細の区分（GET /api/receipt-categories）。
type Category struct {
	ID       int    `json:"id"`
	Code     string `json:"code"`
	Name     string `json:"name"`
	Behavior int    `json:"behavior"`
}

// 入金の明細の区分の扱い（本体の LineBehavior）。
const (
	// BehaviorBankTransfer は、振込（普通預金）。
	BehaviorBankTransfer = 12
	// BehaviorBankFee は、手数料（支払手数料）。
	BehaviorBankFee = 17
)

// ReceiptLine は、登録する入金の明細1行。
type ReceiptLine struct {
	LineCategoryID int    `json:"lineCategoryId"`
	Amount         int64  `json:"amount"`
	BankAccountID  *int   `json:"bankAccountId,omitempty"`
	Note           string `json:"note,omitempty"`
}

// ReceiptRequest は、入金の登録（POST /api/receipts）の本文。
type ReceiptRequest struct {
	SubmissionToken string        `json:"submissionToken"`
	CustomerID      int           `json:"customerId"`
	ReceiptDate     string        `json:"receiptDate"`
	Note            string        `json:"note,omitempty"`
	Lines           []ReceiptLine `json:"lines"`
}

// Registration は、入金の登録の結果。
type Registration struct {
	ID                int    `json:"id"`
	ReceiptNumber     string `json:"receiptNumber"`
	AlreadyRegistered bool   `json:"alreadyRegistered"`
}

// DepositRequest は、未消込の入金を預ける（POST /api/unmatched-receipts）の本文。
type DepositRequest struct {
	SubmissionToken     string `json:"submissionToken"`
	Source              string `json:"source"`
	LineNo              int    `json:"lineNo"`
	ReceiptDate         string `json:"receiptDate"`
	Amount              int64  `json:"amount"`
	PayerName           string `json:"payerName"`
	NormalizedName      string `json:"normalizedName"`
	CandidateCustomerID *int   `json:"candidateCustomerId,omitempty"`
	BankAccountID       *int   `json:"bankAccountId,omitempty"`
	Reason              string `json:"reason,omitempty"`
}

// Deposit は、預けた結果。
type Deposit struct {
	// ID は、未消込の入金の Id（入金としてすでに登録済みで、預けなかったときは 0）。
	ID               int  `json:"id"`
	AlreadyDeposited bool `json:"alreadyDeposited"`
	// AlreadyRegistered は、同じ送信番号の入金が、すでに入金として登録されていたか（そのときは、預けていない）。
	AlreadyRegistered bool `json:"alreadyRegistered"`
	// ReceiptNumber は、登録済みの入金の番号（AlreadyRegistered のとき）。
	ReceiptNumber string `json:"receiptNumber"`
}

// Grant は、API トークンに付いた、機能ごとの権限の1行。
type Grant struct {
	Feature int  `json:"feature"`
	View    bool `json:"view"`
	Edit    bool `json:"edit"`
}

// Me は、API トークンの持ち主と権限（GET /api/me）。
type Me struct {
	Name        string  `json:"name"`
	Permissions []Grant `json:"permissions"`
}

// 本体の機能の番号（PermissionFeature）。
const (
	// FeatureInvoices は、請求。
	FeatureInvoices = 9
	// FeatureReceipts は、入金・銀行・口座。
	FeatureReceipts = 10
)

// CanEdit は、その機能を登録・変更できるか。
func (m Me) CanEdit(feature int) bool {
	for _, g := range m.Permissions {
		if g.Feature == feature && g.Edit {
			return true
		}
	}
	return false
}

// APIError は、本体が返したエラー（ProblemDetails）。
type APIError struct {
	// Status は、HTTP の状態コード。
	Status int
	// Title、Detail は、本体が返した題名と詳細。
	Title, Detail string
	// Errors は、入力の検査のエラー（項目ごとの理由。400 のとき）。
	Errors map[string][]string
	// RetryAfter は、本体が Retry-After で求めた、次の呼び出しまでの待ち時間（なければ 0）。
	RetryAfter time.Duration
}

// ConnectionError は、本体に接続できない・応答を読めない、という通信の失敗。本体が落ちているときなどに起きる。
type ConnectionError struct {
	// Message は、失敗の説明。
	Message string
	// Err は、元のエラー。
	Err error
}

// Error は、エラーの文字。
func (e *ConnectionError) Error() string { return e.Message + ": " + e.Err.Error() }

// Unwrap は、元のエラーを返す。
func (e *ConnectionError) Unwrap() error { return e.Err }

// Error は、エラーの文字。
func (e *APIError) Error() string {
	text := strings.TrimSpace(e.Title + " " + e.Detail)
	if len(e.Errors) > 0 {
		fields := make([]string, 0, len(e.Errors))
		for field := range e.Errors {
			fields = append(fields, field)
		}
		sort.Strings(fields)
		for _, field := range fields {
			text += fmt.Sprintf(" [%s: %s]", field, strings.Join(e.Errors[field], " "))
		}
	}
	if text == "" {
		text = http.StatusText(e.Status)
	}
	return fmt.Sprintf("本体がエラーを返しました（%d）: %s", e.Status, text)
}

// IsAuth は、認証・権限のエラー（401・403）か。このエラーは、続けても全部失敗するので、処理を止める判断に使う。
func IsAuth(err error) bool {
	var apiErr *APIError
	return errors.As(err, &apiErr) && (apiErr.Status == http.StatusUnauthorized || apiErr.Status == http.StatusForbidden)
}

// IsUnavailable は、本体が使えない状態を示すエラーか（通信の失敗、または、再試行の対象の状態コード＝408・429・500・502・503・504）。
// 入力の誤り（400）や送信番号の食い違い（409）のように、本体が応答して内容を判断した結果は、含めない。
// 続けて起きるときは、本体が落ちている・過負荷だと考えて、処理を止める判断に使う。
func IsUnavailable(err error) bool {
	var conn *ConnectionError
	if errors.As(err, &conn) {
		return true
	}
	var apiErr *APIError
	return errors.As(err, &apiErr) && isRetryableStatus(apiErr.Status)
}

// Me は、API トークンの持ち主と権限を読む（GET /api/me）。処理を始める前に、トークンが使えるか・権限が足りるかを確かめるために使う。
func (c *Client) Me(ctx context.Context) (Me, error) {
	var me Me
	if err := c.do(ctx, http.MethodGet, "/api/me", nil, &me); err != nil {
		return Me{}, fmt.Errorf("API トークンを確かめられません: %w", err)
	}
	return me, nil
}

// Customers は、入金を登録できる請求先の一覧を読む（GET /api/billing-customers）。
func (c *Client) Customers(ctx context.Context) ([]matcher.Customer, error) {
	var list []matcher.Customer
	if err := c.do(ctx, http.MethodGet, "/api/billing-customers", nil, &list); err != nil {
		return nil, fmt.Errorf("請求先の一覧を読めません: %w", err)
	}
	return list, nil
}

// BankAccounts は、自社の銀行口座の一覧を読む（GET /api/bank-accounts）。
func (c *Client) BankAccounts(ctx context.Context) ([]BankAccount, error) {
	var list []BankAccount
	if err := c.do(ctx, http.MethodGet, "/api/bank-accounts", nil, &list); err != nil {
		return nil, fmt.Errorf("自社の銀行口座の一覧を読めません: %w", err)
	}
	return list, nil
}

// Categories は、入金の明細の区分の一覧を読む（GET /api/receipt-categories）。
func (c *Client) Categories(ctx context.Context) ([]Category, error) {
	var list []Category
	if err := c.do(ctx, http.MethodGet, "/api/receipt-categories", nil, &list); err != nil {
		return nil, fmt.Errorf("入金の区分の一覧を読めません: %w", err)
	}
	return list, nil
}

// Register は、入金を登録する。同じ送信番号で登録済みなら、新しく登録せず、登録済みの入金を返す（AlreadyRegistered）。
func (c *Client) Register(ctx context.Context, req ReceiptRequest) (Registration, error) {
	var out Registration
	if err := c.do(ctx, http.MethodPost, "/api/receipts", req, &out); err != nil {
		return Registration{}, err
	}
	return out, nil
}

// Deposit は、未消込の入金を預ける。同じ送信番号で預けてあれば、新しく預けず、預けてあるものを返す（AlreadyDeposited）。
func (c *Client) Deposit(ctx context.Context, req DepositRequest) (Deposit, error) {
	var out Deposit
	if err := c.do(ctx, http.MethodPost, "/api/unmatched-receipts", req, &out); err != nil {
		return Deposit{}, err
	}
	return out, nil
}

// do は、リクエストを送り、応答の本文を out に読む。再試行できる失敗は、待ってやり直す。
func (c *Client) do(ctx context.Context, method, path string, body, out any) error {
	var payload []byte
	if body != nil {
		var err error
		if payload, err = json.Marshal(body); err != nil {
			return err
		}
	}
	backoffs := c.Backoffs
	if backoffs == nil {
		backoffs = Backoffs(DefaultFirstWait)
	}
	var lastErr error
	for attempt := 0; ; attempt++ {
		_, retryable, err := c.once(ctx, method, path, payload, out)
		if err == nil {
			return nil
		}
		lastErr = err
		if !retryable || attempt >= len(backoffs) || ctx.Err() != nil {
			return lastErr
		}
		wait := backoffs[attempt]
		var apiErr *APIError
		if errors.As(err, &apiErr) && apiErr.RetryAfter > 0 {
			if apiErr.RetryAfter > maxRetryAfter {
				return lastErr
			}
			wait = max(wait, apiErr.RetryAfter)
		}
		if err := c.sleep(ctx, wait); err != nil {
			return lastErr
		}
	}
}

// once は、リクエストを1回送る。retryable は、同じリクエストをやり直す価値があるか。
func (c *Client) once(ctx context.Context, method, path string, payload []byte, out any) (status int, retryable bool, err error) {
	var reader io.Reader
	if payload != nil {
		reader = bytes.NewReader(payload)
	}
	req, err := http.NewRequestWithContext(ctx, method, strings.TrimRight(c.BaseURL, "/")+path, reader)
	if err != nil {
		return 0, false, err
	}
	req.Header.Set("Authorization", "Bearer "+c.Token)
	req.Header.Set("Accept", "application/json")
	if payload != nil {
		req.Header.Set("Content-Type", "application/json")
	}
	httpClient := c.HTTP
	if httpClient == nil {
		httpClient = defaultHTTP
	}
	resp, err := httpClient.Do(req)
	if err != nil {
		return 0, true, &ConnectionError{Message: "本体に接続できません", Err: err}
	}
	defer resp.Body.Close()
	data, err := io.ReadAll(io.LimitReader(resp.Body, maxResponseBytes))
	if err != nil {
		return resp.StatusCode, true, &ConnectionError{Message: "応答を読めません", Err: err}
	}
	if resp.StatusCode >= 200 && resp.StatusCode < 300 {
		if err := json.Unmarshal(data, out); err != nil {
			return resp.StatusCode, false, fmt.Errorf("応答の JSON が正しくありません: %w", err)
		}
		return resp.StatusCode, false, nil
	}
	apiErr := &APIError{Status: resp.StatusCode}
	var problem struct {
		Title  string              `json:"title"`
		Detail string              `json:"detail"`
		Errors map[string][]string `json:"errors"`
	}
	if json.Unmarshal(data, &problem) == nil {
		apiErr.Title, apiErr.Detail, apiErr.Errors = problem.Title, problem.Detail, problem.Errors
	}
	apiErr.RetryAfter = parseRetryAfter(resp.Header.Get("Retry-After"), time.Now())
	if resp.StatusCode >= 300 && resp.StatusCode < 400 {
		apiErr.Title = "リダイレクトされました。--api-url が、https:// の正しい URL か確かめてください（移動先: " + resp.Header.Get("Location") + "）"
	}
	return resp.StatusCode, isRetryableStatus(resp.StatusCode), apiErr
}

// parseRetryAfter は、Retry-After ヘッダー（秒数、または日時）を、待ち時間にする。なければ・読めなければ・過去なら 0。
// now は、日時との差を求める基準（テストで固定できるよう、引数にしている）。
func parseRetryAfter(value string, now time.Time) time.Duration {
	value = strings.TrimSpace(value)
	if value == "" {
		return 0
	}
	if seconds, err := strconv.ParseInt(value, 10, 64); err == nil {
		// 桁あふれを避けるため、1日で打ち切る（どのみち maxRetryAfter より長い）。
		return time.Duration(min(max(seconds, 0), 86400)) * time.Second
	}
	if at, err := http.ParseTime(value); err == nil {
		return max(at.Sub(now), 0)
	}
	return 0
}

// isRetryableStatus は、再試行する状態コードか（一時的な失敗）。
func isRetryableStatus(status int) bool {
	switch status {
	case http.StatusRequestTimeout, http.StatusTooManyRequests, http.StatusInternalServerError,
		http.StatusBadGateway, http.StatusServiceUnavailable, http.StatusGatewayTimeout:
		return true
	}
	return false
}

// sleep は、待つ。待っている間にキャンセルされたら、すぐ戻る。
func (c *Client) sleep(ctx context.Context, d time.Duration) error {
	if c.Sleep != nil {
		return c.Sleep(ctx, d)
	}
	timer := time.NewTimer(d)
	defer timer.Stop()
	select {
	case <-ctx.Done():
		return ctx.Err()
	case <-timer.C:
		return nil
	}
}
