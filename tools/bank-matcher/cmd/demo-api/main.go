// demo-api は、bank-matcher の --commit を試すための、本体の入金の API の擬似のサーバー。
// 本体（ASP.NET Core）を動かさなくても、登録と預けの流れ・送信番号による二重の防止・再試行を確かめられる。
// データはメモリだけに持ち、止めると消える。実際の本体の代わりにはならない（検査や仕訳はしない）。
package main

import (
	"encoding/json"
	"flag"
	"fmt"
	"io"
	"log"
	"net/http"
	"os"
	"sync"

	"github.com/nexlet13-byte/BusinessCoreSystem/tools/bank-matcher/internal/matcher"
)

// demoToken は、このサーバーが受け付ける API トークン。
const demoToken = "bcs_demo"

func main() {
	addr := flag.String("addr", "localhost:8099", "待ち受けるアドレス")
	customersPath := flag.String("customers", "sample/customers.json", "請求先の一覧の JSON ファイル")
	flag.Parse()
	data, err := os.ReadFile(*customersPath)
	if err != nil {
		log.Fatalf("請求先の一覧を読めません: %v", err)
	}
	var customers []matcher.Customer
	if err := json.Unmarshal(data, &customers); err != nil {
		log.Fatalf("請求先の一覧の JSON が正しくありません: %v", err)
	}
	fmt.Printf("擬似の本体を %s で起動しました。API トークンは %s です。止めるときは Ctrl+C。\n", *addr, demoToken)
	log.Fatal(http.ListenAndServe(*addr, newServer(customers, os.Stdout)))
}

// server は、擬似の本体。送信番号ごとに、登録・預けを覚える。
type server struct {
	customers []matcher.Customer
	log       io.Writer

	mu       sync.Mutex
	receipts map[string]int
	deposits map[string]int
	// paid は、請求先ごとに登録した入金の合計（本体と同じく、入金残から引く）。
	paid map[int]int64
}

// newServer は、擬似の本体の受け口を作る。
func newServer(customers []matcher.Customer, log io.Writer) http.Handler {
	s := &server{customers: customers, log: log, receipts: map[string]int{}, deposits: map[string]int{}, paid: map[int]int64{}}
	mux := http.NewServeMux()
	mux.HandleFunc("GET /api/me", s.auth(func(w http.ResponseWriter, _ *http.Request) {
		writeJSON(w, http.StatusOK, map[string]any{"name": "demo", "permissions": []map[string]any{
			{"feature": 9, "name": "請求", "view": true, "edit": false, "cancel": false},
			{"feature": 10, "name": "入金・銀行・口座", "view": true, "edit": true, "cancel": false},
		}})
	}))
	mux.HandleFunc("GET /api/billing-customers", s.auth(s.billingCustomers))
	mux.HandleFunc("GET /api/bank-accounts", s.auth(func(w http.ResponseWriter, _ *http.Request) { writeJSON(w, http.StatusOK, accounts) }))
	mux.HandleFunc("GET /api/receipt-categories", s.auth(func(w http.ResponseWriter, _ *http.Request) { writeJSON(w, http.StatusOK, categories) }))
	mux.HandleFunc("POST /api/receipts", s.auth(s.postReceipt))
	mux.HandleFunc("POST /api/unmatched-receipts", s.auth(s.postDeposit))
	return mux
}

// billingCustomers は、請求先の一覧を返す。登録した入金の分は、入金残から引く（流し直すと、入金残がなくなっている）。
func (s *server) billingCustomers(w http.ResponseWriter, _ *http.Request) {
	s.mu.Lock()
	defer s.mu.Unlock()
	list := make([]matcher.Customer, len(s.customers))
	copy(list, s.customers)
	for i := range list {
		list[i].Balance -= s.paid[list[i].ID]
	}
	writeJSON(w, http.StatusOK, list)
}

// accounts は、サンプルの入金明細の3口座に対応する、自社の銀行口座。
var accounts = []map[string]any{
	{"id": 11, "code": "B001", "bankCode": "0005", "bankName": "三菱UFJ銀行", "branchCode": "001", "branchName": "本店", "depositType": 1, "accountNumber": "1234567", "holderName": "ｶ)ｷｶﾝｷﾞﾖｳﾑ"},
	{"id": 12, "code": "B002", "bankCode": "0005", "bankName": "三菱UFJ銀行", "branchCode": "002", "branchName": "支店", "depositType": 2, "accountNumber": "7654321", "holderName": "ｶ)ｷｶﾝｷﾞﾖｳﾑ"},
	{"id": 13, "code": "B003", "bankCode": "0005", "bankName": "三菱UFJ銀行", "branchCode": "003", "branchName": "別支店", "depositType": 2, "accountNumber": "111222", "holderName": "ｶ)ｷｶﾝｷﾞﾖｳﾑ"},
}

// categories は、入金の明細の区分（振込と手数料）。
var categories = []map[string]any{
	{"id": 1, "code": "01", "name": "振込", "behavior": 12},
	{"id": 7, "code": "07", "name": "手数料", "behavior": 17},
}

// auth は、Bearer のトークンを確かめる。
func (s *server) auth(next http.HandlerFunc) http.HandlerFunc {
	return func(w http.ResponseWriter, r *http.Request) {
		if r.Header.Get("Authorization") != "Bearer "+demoToken {
			writeJSON(w, http.StatusUnauthorized, map[string]any{"title": "認証できません。", "detail": "API トークンが正しくありません。"})
			return
		}
		next(w, r)
	}
}

// readBody は、POST の本文と送信番号を読む。読めなければ 400 を返して、ok を false にする。
func readBody(w http.ResponseWriter, r *http.Request) (body map[string]any, token string, ok bool) {
	if err := json.NewDecoder(io.LimitReader(r.Body, 1<<20)).Decode(&body); err != nil {
		writeJSON(w, http.StatusBadRequest, map[string]any{"title": "本文が正しくありません。", "detail": err.Error()})
		return nil, "", false
	}
	token, _ = body["submissionToken"].(string)
	if token == "" {
		writeJSON(w, http.StatusBadRequest, map[string]any{"title": "送信番号が必要です。"})
		return nil, "", false
	}
	return body, token, true
}

// postReceipt は、入金の登録を受け付ける。同じ送信番号の2回目は、新しく作らず、200 で済みを返す。
func (s *server) postReceipt(w http.ResponseWriter, r *http.Request) {
	body, token, ok := readBody(w, r)
	if !ok {
		return
	}
	s.mu.Lock()
	id, already := s.receipts[token]
	if !already {
		id = len(s.receipts) + 1
		s.receipts[token] = id
		var total int64
		lines, _ := body["lines"].([]any)
		for _, l := range lines {
			if m, ok := l.(map[string]any); ok {
				amount, _ := m["amount"].(float64)
				total += int64(amount)
			}
		}
		customerID, _ := body["customerId"].(float64)
		s.paid[int(customerID)] += total
	}
	s.mu.Unlock()
	s.record(r, token, already)
	writeJSON(w, statusOf(already), map[string]any{"id": id, "receiptNumber": fmt.Sprintf("R-%04d", id), "alreadyRegistered": already})
}

// postDeposit は、未消込の入金の預けを受け付ける。同じ送信番号で入金として登録済みなら、預けずに「登録済み」を返す（本体と同じ）。
func (s *server) postDeposit(w http.ResponseWriter, r *http.Request) {
	_, token, ok := readBody(w, r)
	if !ok {
		return
	}
	s.mu.Lock()
	receiptID, registered := s.receipts[token]
	id, already := s.deposits[token]
	if !registered && !already {
		id = len(s.deposits) + 1
		s.deposits[token] = id
	}
	s.mu.Unlock()
	if registered {
		s.record(r, token, true)
		writeJSON(w, http.StatusOK, map[string]any{"id": nil, "alreadyDeposited": false, "alreadyRegistered": true, "receiptNumber": fmt.Sprintf("R-%04d", receiptID)})
		return
	}
	s.record(r, token, already)
	writeJSON(w, statusOf(already), map[string]any{"id": id, "alreadyDeposited": already, "alreadyRegistered": false})
}

// statusOf は、新しく作ったら 201、済みなら 200。
func statusOf(already bool) int {
	if already {
		return http.StatusOK
	}
	return http.StatusCreated
}

// record は、受け付けた POST を記録する。
func (s *server) record(r *http.Request, token string, already bool) {
	flag := "新規"
	if already {
		flag = "済み"
	}
	fmt.Fprintf(s.log, "%s %s 送信番号 %s → %s\n", r.Method, r.URL.Path, token, flag)
}

// writeJSON は、JSON を書く。
func writeJSON(w http.ResponseWriter, status int, v any) {
	w.Header().Set("Content-Type", "application/json")
	w.WriteHeader(status)
	_ = json.NewEncoder(w).Encode(v)
}
