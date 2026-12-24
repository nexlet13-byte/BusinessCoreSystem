// bank-matcher は、銀行の入金明細（三菱UFJ銀行の全銀形式・標準フォーマット）を読み、
// 振込人名と金額から請求先を特定して、自動で登録できる入金と、人が確定する入金に分けて報告する。
//
// 既定は、本体に書き込まず、結果の報告だけをする。請求先の一覧は、JSON のファイル（--customers）で渡すか、
// 本体の API（--api-url と、環境変数 BANK_MATCHER_TOKEN の API トークン）から読む。
// --commit を付けると、自動で登録する入金を入金として登録し、迷う入金を未消込の入金として本体に預ける。
package main

import (
	"context"
	"encoding/json"
	"errors"
	"flag"
	"fmt"
	"io"
	"net/url"
	"os"
	"os/signal"
	"path/filepath"
	"strconv"
	"strings"

	"github.com/nexlet13-byte/BusinessCoreSystem/tools/bank-matcher/internal/client"
	"github.com/nexlet13-byte/BusinessCoreSystem/tools/bank-matcher/internal/commit"
	"github.com/nexlet13-byte/BusinessCoreSystem/tools/bank-matcher/internal/matcher"
	"github.com/nexlet13-byte/BusinessCoreSystem/tools/bank-matcher/internal/report"
	"github.com/nexlet13-byte/BusinessCoreSystem/tools/bank-matcher/internal/zengin"
)

// 終了コードと使い方の表示。0 と 1 は、report.Report.ExitCode が決める。
const (
	exitFatal    = 2
	usageMessage = "使い方: bank-matcher --file 入金明細.txt (--customers 請求先.json | --api-url 本体のURL) [--commit] [--fees 110,165,220,330] [--json]"
)

// 環境変数の名前。API トークンは、コマンドラインに出る（履歴やプロセス一覧に残る）ので、引数では受け取らない。
const (
	envToken  = "BANK_MATCHER_TOKEN"
	envAPIURL = "BANK_MATCHER_API_URL"
)

func main() {
	os.Exit(run(os.Args[1:], os.Stdout, os.Stderr))
}

// run は、コマンドの本体。引数と出力先を受け取るので、テストから呼べる。
// 終了コードを返す（0=すべて処理、1=読めない行・処理しなかった口座・登録に失敗した行・要確認がある、2=ファイル全体が処理できない・使い方の誤り）。
func run(args []string, stdout, stderr io.Writer) int {
	ctx, stop := signal.NotifyContext(context.Background(), os.Interrupt)
	defer stop()
	return runContext(ctx, args, stdout, stderr)
}

// runContext は、run の本体。キャンセルできる文脈を受け取るので、テストから呼べる。
func runContext(ctx context.Context, args []string, stdout, stderr io.Writer) int {
	fs := flag.NewFlagSet("bank-matcher", flag.ContinueOnError)
	fs.SetOutput(stderr)
	file := fs.String("file", "", "入金明細のファイル（全銀形式・標準フォーマット）")
	customersPath := fs.String("customers", "", "請求先の一覧の JSON ファイル（--api-url を使わないとき）")
	apiURL := fs.String("api-url", os.Getenv(envAPIURL), "本体の URL。指定すると、請求先と自社の口座を本体の API から読む（環境変数 "+envAPIURL+" でも指定できる）")
	retryWait := fs.Duration("retry-wait", client.DefaultFirstWait, "本体への通信を再試行するときの最初の待ち時間（待ちは倍にして3回まで再試行する）")
	maxOutage := fs.Int("max-outage", commit.DefaultMaxOutage, "本体が使えない状態（接続できない・一時的なエラー）が何件続いたら、登録を止めるか（0 なら止めない）")
	feesArg := fs.String("fees", joinFees(matcher.DefaultFees), "振込手数料の候補（円、カンマ区切り）")
	asJSON := fs.Bool("json", false, "レポートを JSON で出す")
	doCommit := fs.Bool("commit", false, "本体に入金を登録し、迷う入金を未消込として預ける（指定しなければ、結果の報告だけをする）。--api-url が要る")
	if err := fs.Parse(args); err != nil {
		return exitFatal
	}
	// 環境変数の URL は、--api-url の既定値。--customers を明示したときは、環境変数の URL より、--customers を優先する。
	apiURLGiven := false
	fs.Visit(func(f *flag.Flag) { apiURLGiven = apiURLGiven || f.Name == "api-url" })
	if *customersPath != "" && !apiURLGiven {
		*apiURL = ""
	}
	if *file == "" || (*customersPath == "" && *apiURL == "") || (*customersPath != "" && *apiURL != "") {
		fmt.Fprintln(stderr, usageMessage)
		return exitFatal
	}
	if *doCommit && *apiURL == "" {
		fmt.Fprintln(stderr, "エラー: --commit は、本体の API に書き込むので、--api-url（または環境変数 "+envAPIURL+"）が要ります")
		return exitFatal
	}
	if *retryWait <= 0 {
		fmt.Fprintln(stderr, "エラー: --retry-wait は、0 より長い時間を指定してください")
		return exitFatal
	}
	if *maxOutage < 0 {
		fmt.Fprintln(stderr, "エラー: --max-outage は、0 以上を指定してください")
		return exitFatal
	}
	fees, err := parseFees(*feesArg)
	if err != nil {
		fmt.Fprintln(stderr, "エラー:", err)
		return exitFatal
	}
	var api *client.Client
	if *apiURL != "" {
		if err := validateAPIURL(*apiURL); err != nil {
			fmt.Fprintln(stderr, "エラー:", err)
			return exitFatal
		}
		token := strings.TrimSpace(os.Getenv(envToken))
		if token == "" {
			fmt.Fprintln(stderr, "エラー: API トークンを、環境変数 "+envToken+" に設定してください（本体の「API 連携」の画面で発行します）")
			return exitFatal
		}
		api = &client.Client{BaseURL: *apiURL, Token: token, Backoffs: client.Backoffs(*retryWait)}
		if *doCommit {
			// 書き込む前に、トークンが使えるか・入金の登録の権限があるかを確かめる（足りないまま、行ごとに失敗させない）。
			me, err := api.Me(ctx)
			if err == nil && !me.CanEdit(client.FeatureReceipts) {
				err = errors.New("この API トークンには、入金の「登録」の権限がありません（本体の「API 連携」の画面で、権限を確かめてください）")
			}
			if err != nil {
				fmt.Fprintln(stderr, "エラー:", err)
				return exitFatal
			}
		}
	}
	var customers []matcher.Customer
	if api != nil {
		customers, err = api.Customers(ctx)
	} else {
		customers, err = loadCustomers(*customersPath)
	}
	if err != nil {
		fmt.Fprintln(stderr, "エラー:", err)
		return exitFatal
	}

	f, err := os.Open(*file)
	if err != nil {
		fmt.Fprintln(stderr, "エラー: 入金明細を開けません:", err)
		return exitFatal
	}
	defer f.Close()
	parsed, err := zengin.Parse(f, zengin.MUFG)
	if err != nil {
		fmt.Fprintln(stderr, "エラー:", err)
		return exitFatal
	}

	var rep report.Report
	stopped := false // 認証・権限のエラー、本体が使えない状態、キャンセルで、登録を途中で止めたか
	if api == nil {
		rep = report.Build(parsed, matcher.New(customers, fees))
	} else {
		var cats commit.Categories
		accounts, err := api.BankAccounts(ctx)
		if err == nil && *doCommit {
			var list []client.Category
			if list, err = api.Categories(ctx); err == nil {
				cats, err = commit.FindCategories(list)
			}
		}
		if err != nil {
			fmt.Fprintln(stderr, "エラー:", err)
			return exitFatal
		}
		rep = report.BuildWith(parsed, matcher.New(customers, fees), commit.MatchAccounts(parsed, zengin.MUFG.BankCode, accounts))
		if *doCommit {
			stopped = commit.RunWith(ctx, api, &rep, cats, filepath.Base(*file), *maxOutage)
		}
	}
	if *asJSON {
		err = report.WriteJSON(stdout, rep)
	} else {
		err = report.WriteText(stdout, rep)
	}
	if err != nil {
		fmt.Fprintln(stderr, "エラー: レポートを書けません:", err)
		return exitFatal
	}
	if stopped {
		return exitFatal
	}
	return rep.ExitCode()
}

// validateAPIURL は、本体の URL を確かめる。トークンを平文で送らないよう、https だけを許す
// （自分の PC の localhost・127.0.0.1・::1 だけは、試すために http も許す）。
func validateAPIURL(raw string) error {
	u, err := url.Parse(raw)
	if err != nil || u.Host == "" || (u.Scheme != "https" && u.Scheme != "http") {
		return fmt.Errorf("--api-url は、https://ホスト名 の形で指定してください（%q）", raw)
	}
	if u.Scheme == "http" {
		switch u.Hostname() {
		case "localhost", "127.0.0.1", "::1":
		default:
			return fmt.Errorf("--api-url が http:// です。API トークンが平文で流れるので、https:// を指定してください（http:// が使えるのは localhost だけです）")
		}
	}
	return nil
}

// loadCustomers は、請求先の一覧の JSON を読む。
func loadCustomers(path string) ([]matcher.Customer, error) {
	data, err := os.ReadFile(path)
	if err != nil {
		return nil, fmt.Errorf("請求先の一覧を読めません: %w", err)
	}
	var customers []matcher.Customer
	if err := json.Unmarshal(data, &customers); err != nil {
		return nil, fmt.Errorf("請求先の一覧の JSON が正しくありません: %w", err)
	}
	return customers, nil
}

// parseFees は、「110,165」の形の手数料の候補を数にする。
func parseFees(s string) ([]int64, error) {
	var fees []int64
	for _, part := range strings.Split(s, ",") {
		part = strings.TrimSpace(part)
		if part == "" {
			continue
		}
		n, err := strconv.ParseInt(part, 10, 64)
		if err != nil || n <= 0 {
			return nil, errors.New("--fees は、正の整数をカンマで区切って指定してください")
		}
		fees = append(fees, n)
	}
	return fees, nil
}

// joinFees は、手数料の候補を「110,165」の形の文字列にする。
func joinFees(fees []int64) string {
	parts := make([]string, 0, len(fees))
	for _, f := range fees {
		parts = append(parts, strconv.FormatInt(f, 10))
	}
	return strings.Join(parts, ",")
}
