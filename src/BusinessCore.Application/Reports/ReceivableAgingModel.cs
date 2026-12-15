using BusinessCore.Domain.Billing;

namespace BusinessCore.Application.Reports;

/// <summary>売掛金年齢表の1行（請求先）。</summary>
/// <param name="CustomerCode">請求先コード。</param>
/// <param name="CustomerName">請求先名。</param>
/// <param name="StaffCode">営業担当者の社員コード。担当者なしは null。</param>
/// <param name="StaffName">営業担当者の氏名。担当者なしは null。</param>
/// <param name="Amounts">発生月で分けた金額。</param>
public sealed record ReceivableAgingRow(
    string CustomerCode, string CustomerName, string? StaffCode, string? StaffName, AgingBuckets Amounts);

/// <summary>担当者ごとのまとまり。小計を出さない場合は、全件を1つにまとめる。</summary>
/// <param name="Label">見出し（担当者）。小計を出さない場合は null。</param>
/// <param name="Rows">行。</param>
public sealed record ReceivableAgingGroup(string? Label, IReadOnlyList<ReceivableAgingRow> Rows)
{
    /// <summary>小計。</summary>
    public AgingBuckets Subtotal => AgingBuckets.Sum(Rows.Select(r => r.Amounts));
}

/// <summary>売掛金年齢表。</summary>
/// <param name="Month">対象の月の初日（月末の残高を分ける）。</param>
/// <param name="Conditions">指定した条件（帳票の見出しに出す）。指定がなければ空。</param>
/// <param name="Groups">担当者ごとのまとまり。</param>
public sealed record ReceivableAgingModel(DateOnly Month, string Conditions, IReadOnlyList<ReceivableAgingGroup> Groups)
{
    /// <summary>担当者ごとの小計を出すか。</summary>
    public bool HasSubtotals => Groups.Any(g => g.Label is not null);

    /// <summary>合計。</summary>
    public AgingBuckets Total => AgingBuckets.Sum(Groups.Select(g => g.Subtotal));

    /// <summary>行がないか。</summary>
    public bool IsEmpty => Groups.All(g => g.Rows.Count == 0);
}

/// <summary>売掛金年齢表の PDF を作る。</summary>
public interface IReceivableAgingRenderer
{
    /// <summary>売掛金年齢表を PDF にする。</summary>
    /// <param name="model">年齢表の内容。</param>
    /// <returns>PDF のバイト列。</returns>
    byte[] Render(ReceivableAgingModel model);
}
