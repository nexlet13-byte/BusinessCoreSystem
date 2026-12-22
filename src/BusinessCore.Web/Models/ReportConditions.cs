using BusinessCore.Application.Lookup;
using BusinessCore.Application.Reports;
using BusinessCore.Domain.Masters;

namespace BusinessCore.Web.Models;

/// <summary>請求一覧表の画面の条件。</summary>
public sealed class InvoiceSummaryInput
{
    /// <summary>締日の開始（yyyy-MM-dd）。</summary>
    public string? From { get; set; }

    /// <summary>締日の終了（yyyy-MM-dd）。</summary>
    public string? To { get; set; }

    /// <summary>営業担当者の社員コード。</summary>
    public string? StaffCode { get; set; }

    /// <summary>請求先コードの開始。</summary>
    public string? CustomerCodeFrom { get; set; }

    /// <summary>請求先コードの終了。</summary>
    public string? CustomerCodeTo { get; set; }

    /// <summary>担当者ごとに小計を出すか。</summary>
    public bool Subtotals { get; set; }

    /// <summary>今回請求額が0円以下の請求先を除くか。</summary>
    public bool ExcludeZero { get; set; }

    /// <summary>繰越を表示しないか。</summary>
    public bool HideCarryOver { get; set; }
}

/// <summary>得意先元帳の画面の条件。</summary>
public sealed class CustomerLedgerInput
{
    /// <summary><see cref="Unit"/> の「得意先ごと」の値。</summary>
    public const string ByCustomer = "customer";

    /// <summary>期間の開始日（yyyy-MM-dd）。</summary>
    public string? From { get; set; }

    /// <summary>期間の終了日（yyyy-MM-dd）。</summary>
    public string? To { get; set; }

    /// <summary>単位。<see cref="ByCustomer"/> は得意先ごと、それ以外は請求先ごと。</summary>
    public string? Unit { get; set; }

    /// <summary>営業担当者の社員コード。</summary>
    public string? StaffCode { get; set; }

    /// <summary>得意先コードの開始。</summary>
    public string? CustomerCodeFrom { get; set; }

    /// <summary>得意先コードの終了。</summary>
    public string? CustomerCodeTo { get; set; }

    /// <summary>画面に表示する会社のコード。</summary>
    public string? Show { get; set; }
}

/// <summary>一覧表の条件のうち、担当者と請求先コードの範囲の入力欄。</summary>
/// <param name="Staff">担当者。</param>
/// <param name="CustomerFrom">請求先コードの開始。</param>
/// <param name="CustomerTo">請求先コードの終了。</param>
/// <param name="CodeName">コードの欄の見出し（請求先、得意先）。</param>
public sealed record ReportTargetFields(
    LookupFieldViewModel Staff, LookupFieldViewModel CustomerFrom, LookupFieldViewModel CustomerTo, string CodeName);

/// <summary>一覧表の条件の入力欄を作る。</summary>
public static class ReportTargetFieldsExtensions
{
    /// <summary>入力されたコードから、名称を表示する入力欄を作る（無効なマスタも対象）。</summary>
    /// <param name="lookup">マスタの検索。</param>
    /// <param name="staffCode">営業担当者の社員コード。</param>
    /// <param name="customerCodeFrom">請求先コードの開始。</param>
    /// <param name="customerCodeTo">請求先コードの終了。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <param name="codeName">コードの欄の見出し。</param>
    /// <returns>入力欄。</returns>
    public static async Task<ReportTargetFields> TargetFieldsAsync(
        this MasterLookupService lookup, string? staffCode, string? customerCodeFrom, string? customerCodeTo, CancellationToken ct,
        string codeName = "請求先")
    {
        ArgumentNullException.ThrowIfNull(lookup);

        async Task<LookupItem?> FindAsync(LookupType type, string? code)
            => string.IsNullOrWhiteSpace(code) ? null : await lookup.FindByCodeAsync(type, code, includeInactive: true, ct: ct);

        return new ReportTargetFields(
            new LookupFieldViewModel("担当者", await FindAsync(LookupType.Employee, staffCode), InputName: "staffCode", Value: staffCode),
            new LookupFieldViewModel($"{codeName}（開始）", await FindAsync(LookupType.Customer, customerCodeFrom), InputName: "customerCodeFrom", Value: customerCodeFrom),
            new LookupFieldViewModel($"{codeName}（終了）", await FindAsync(LookupType.Customer, customerCodeTo), InputName: "customerCodeTo", Value: customerCodeTo),
            codeName);
    }
}

/// <summary>売上集計の画面の条件。</summary>
public sealed class SalesSummaryInput
{
    /// <summary>売上日の開始（yyyy-MM-dd）。</summary>
    public string? From { get; set; }

    /// <summary>売上日の終了（yyyy-MM-dd）。</summary>
    public string? To { get; set; }

    /// <summary>1段目の軸。指定がなければ売上日。</summary>
    public SalesSummaryAxis? First { get; set; }

    /// <summary>2段目の軸。指定なしは null。</summary>
    public SalesSummaryAxis? Second { get; set; }

    /// <summary>売上伝票の担当者の社員コード。</summary>
    public string? StaffCode { get; set; }

    /// <summary>得意先コードの開始。</summary>
    public string? CustomerCodeFrom { get; set; }

    /// <summary>得意先コードの終了。</summary>
    public string? CustomerCodeTo { get; set; }

    /// <summary>前年同期（売上日の範囲を1年前にずらした期間）の売上と比べるか。</summary>
    public bool Compare { get; set; }
}

/// <summary>入金集計の画面の条件。</summary>
public sealed class ReceiptSummaryInput
{
    /// <summary>入金日の開始（yyyy-MM-dd）。</summary>
    public string? From { get; set; }

    /// <summary>入金日の終了（yyyy-MM-dd）。</summary>
    public string? To { get; set; }

    /// <summary>1段目の軸。指定がなければ入金日。</summary>
    public ReceiptSummaryAxis? First { get; set; }

    /// <summary>2段目の軸。指定なしは null。</summary>
    public ReceiptSummaryAxis? Second { get; set; }

    /// <summary>営業担当者の社員コード（得意先マスタの今の担当者）。</summary>
    public string? StaffCode { get; set; }

    /// <summary>請求先コードの開始。</summary>
    public string? CustomerCodeFrom { get; set; }

    /// <summary>請求先コードの終了。</summary>
    public string? CustomerCodeTo { get; set; }

    /// <summary>前年同期（入金日の範囲を1年前にずらした期間）の入金と比べるか。</summary>
    public bool Compare { get; set; }
}

/// <summary>売上明細一覧の画面の条件。</summary>
public sealed class SalesDetailListInput
{
    /// <summary>売上日の開始（yyyy-MM-dd）。</summary>
    public string? From { get; set; }

    /// <summary>売上日の終了（yyyy-MM-dd）。</summary>
    public string? To { get; set; }

    /// <summary>並び。指定がなければ売上日順。</summary>
    public SalesDetailSort? Sort { get; set; }

    /// <summary>売上伝票の担当者の社員コード。</summary>
    public string? StaffCode { get; set; }

    /// <summary>得意先コードの開始。</summary>
    public string? CustomerCodeFrom { get; set; }

    /// <summary>得意先コードの終了。</summary>
    public string? CustomerCodeTo { get; set; }

    /// <summary>商品コード。</summary>
    public string? ProductCode { get; set; }

    /// <summary>ページ番号（画面だけ）。</summary>
    public int Page { get; set; } = 1;
}

/// <summary>受注残一覧の画面の条件。</summary>
public sealed class OrderBacklogInput
{
    /// <summary>受注日の開始（yyyy-MM-dd。指定なしは空）。</summary>
    public string? From { get; set; }

    /// <summary>受注日の終了（yyyy-MM-dd。指定なしは空）。</summary>
    public string? To { get; set; }

    /// <summary>並び。指定がなければ受注日順。</summary>
    public OrderBacklogSort? Sort { get; set; }

    /// <summary>受注の担当者の社員コード。</summary>
    public string? StaffCode { get; set; }

    /// <summary>得意先コードの開始。</summary>
    public string? CustomerCodeFrom { get; set; }

    /// <summary>得意先コードの終了。</summary>
    public string? CustomerCodeTo { get; set; }

    /// <summary>商品コード。</summary>
    public string? ProductCode { get; set; }

    /// <summary>納期超過だけにするか。</summary>
    public bool OverdueOnly { get; set; }

    /// <summary>ページ番号（画面だけ）。</summary>
    public int Page { get; set; } = 1;
}

/// <summary>入金明細一覧の画面の条件。</summary>
public sealed class ReceiptDetailListInput
{
    /// <summary>入金日の開始（yyyy-MM-dd）。</summary>
    public string? From { get; set; }

    /// <summary>入金日の終了（yyyy-MM-dd）。</summary>
    public string? To { get; set; }

    /// <summary>並び。指定がなければ入金日順。</summary>
    public ReceiptDetailSort? Sort { get; set; }

    /// <summary>営業担当者の社員コード。</summary>
    public string? StaffCode { get; set; }

    /// <summary>請求先コードの開始。</summary>
    public string? CustomerCodeFrom { get; set; }

    /// <summary>請求先コードの終了。</summary>
    public string? CustomerCodeTo { get; set; }

    /// <summary>区分の扱い（指定なしは全区分）。</summary>
    public LineBehavior? Behavior { get; set; }

    /// <summary>ページ番号（画面だけ）。</summary>
    public int Page { get; set; } = 1;
}

/// <summary>入金残一覧の画面の条件。</summary>
public sealed class ReceiptBalanceListInput
{
    /// <summary>基準日（yyyy-MM-dd）。指定がなければ今日。</summary>
    public string? AsOf { get; set; }

    /// <summary>営業担当者の社員コード。</summary>
    public string? StaffCode { get; set; }

    /// <summary>請求先コードの開始。</summary>
    public string? CustomerCodeFrom { get; set; }

    /// <summary>請求先コードの終了。</summary>
    public string? CustomerCodeTo { get; set; }

    /// <summary>並び。指定がなければ請求先コード順。</summary>
    public ReceiptBalanceSort? Sort { get; set; }

    /// <summary>入金残があるものだけにするか。画面を最初に開いたときは true。</summary>
    public bool OutstandingOnly { get; set; }

    /// <summary>入金予定日を過ぎたものだけにするか。</summary>
    public bool OverdueOnly { get; set; }

    /// <summary>担当者ごとに小計を出すか。</summary>
    public bool Subtotals { get; set; }

    /// <summary>画面を検索ボタンから開いたか（false なら、初期の条件で開く）。</summary>
    public bool Searched { get; set; }
}
