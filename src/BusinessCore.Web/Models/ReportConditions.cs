using BusinessCore.Application.Lookup;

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

/// <summary>一覧表の条件のうち、担当者と請求先コードの範囲の入力欄。</summary>
/// <param name="Staff">担当者。</param>
/// <param name="CustomerFrom">請求先コードの開始。</param>
/// <param name="CustomerTo">請求先コードの終了。</param>
public sealed record ReportTargetFields(
    LookupFieldViewModel Staff, LookupFieldViewModel CustomerFrom, LookupFieldViewModel CustomerTo);

/// <summary>一覧表の条件の入力欄を作る。</summary>
public static class ReportTargetFieldsExtensions
{
    /// <summary>入力されたコードから、名称を表示する入力欄を作る（無効なマスタも対象）。</summary>
    /// <param name="lookup">マスタの検索。</param>
    /// <param name="staffCode">営業担当者の社員コード。</param>
    /// <param name="customerCodeFrom">請求先コードの開始。</param>
    /// <param name="customerCodeTo">請求先コードの終了。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>入力欄。</returns>
    public static async Task<ReportTargetFields> TargetFieldsAsync(
        this MasterLookupService lookup, string? staffCode, string? customerCodeFrom, string? customerCodeTo, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(lookup);

        async Task<LookupItem?> FindAsync(LookupType type, string? code)
            => string.IsNullOrWhiteSpace(code) ? null : await lookup.FindByCodeAsync(type, code, includeInactive: true, ct: ct);

        return new ReportTargetFields(
            new LookupFieldViewModel("担当者", await FindAsync(LookupType.Employee, staffCode), InputName: "staffCode", Value: staffCode),
            new LookupFieldViewModel("請求先（開始）", await FindAsync(LookupType.Customer, customerCodeFrom), InputName: "customerCodeFrom", Value: customerCodeFrom),
            new LookupFieldViewModel("請求先（終了）", await FindAsync(LookupType.Customer, customerCodeTo), InputName: "customerCodeTo", Value: customerCodeTo));
    }
}
