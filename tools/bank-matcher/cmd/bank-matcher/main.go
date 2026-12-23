// bank-matcher は、銀行の入金明細（三菱UFJ銀行の全銀形式・標準フォーマット）を読み、
// 振込人名と金額から請求先を特定して、自動で登録できる入金と、人が確定する入金に分けて報告する。
//
// 今の版は、本体の API に書き込まず、結果の報告だけをする。請求先の一覧は JSON のファイルで渡す。
// 本体への登録は --commit で明示する（API 連携を作る Pull Request で実装する。今の版は指定するとエラーにする）。
package main

import (
	"encoding/json"
	"errors"
	"flag"
	"fmt"
	"io"
	"os"
	"strconv"
	"strings"

	"github.com/nexlet13-byte/BusinessCoreSystem/tools/bank-matcher/internal/matcher"
	"github.com/nexlet13-byte/BusinessCoreSystem/tools/bank-matcher/internal/report"
	"github.com/nexlet13-byte/BusinessCoreSystem/tools/bank-matcher/internal/zengin"
)

// 終了コードと使い方の表示。0 と 1 は、report.Report.ExitCode が決める。
const (
	exitFatal    = 2
	usageMessage = "使い方: bank-matcher --file 入金明細.txt --customers 請求先.json [--fees 110,165,220,330] [--json]"
)

func main() {
	os.Exit(run(os.Args[1:], os.Stdout, os.Stderr))
}

// run は、コマンドの本体。引数と出力先を受け取るので、テストから呼べる。
// 終了コードを返す（0=すべて処理、1=読めない行・処理しなかった口座がある、2=ファイル全体が処理できない・使い方の誤り）。
func run(args []string, stdout, stderr io.Writer) int {
	fs := flag.NewFlagSet("bank-matcher", flag.ContinueOnError)
	fs.SetOutput(stderr)
	file := fs.String("file", "", "入金明細のファイル（全銀形式・標準フォーマット）")
	customersPath := fs.String("customers", "", "請求先の一覧の JSON ファイル")
	feesArg := fs.String("fees", joinFees(matcher.DefaultFees), "振込手数料の候補（円、カンマ区切り）")
	asJSON := fs.Bool("json", false, "レポートを JSON で出す")
	commit := fs.Bool("commit", false, "本体に入金を登録する（今の版は未実装。指定しなければ、結果の報告だけをする）")
	if err := fs.Parse(args); err != nil {
		return exitFatal
	}
	if *commit {
		fmt.Fprintln(stderr, "エラー: 本体への登録は、まだ実装していません（--commit を付けずに、結果の報告だけを使えます）")
		return exitFatal
	}
	if *file == "" || *customersPath == "" {
		fmt.Fprintln(stderr, usageMessage)
		return exitFatal
	}
	fees, err := parseFees(*feesArg)
	if err != nil {
		fmt.Fprintln(stderr, "エラー:", err)
		return exitFatal
	}
	customers, err := loadCustomers(*customersPath)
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

	rep := report.Build(parsed, matcher.New(customers, fees))
	if *asJSON {
		err = report.WriteJSON(stdout, rep)
	} else {
		err = report.WriteText(stdout, rep)
	}
	if err != nil {
		fmt.Fprintln(stderr, "エラー: レポートを書けません:", err)
		return exitFatal
	}
	return rep.ExitCode()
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
