using System.ComponentModel.DataAnnotations;
using BusinessCore.Domain.Common;

namespace BusinessCore.Domain.Billing;

/// <summary>未消込の入金の状態。</summary>
public enum UnmatchedReceiptStatus
{
    /// <summary>未確定（人が請求先と内訳を確かめる前）。</summary>
    [Display(Name = "未確定")]
    Pending = 1,

    /// <summary>確定した（入金として登録した）。</summary>
    [Display(Name = "確定")]
    Confirmed = 2,

    /// <summary>却下した（入金として登録しない）。</summary>
    [Display(Name = "却下")]
    Rejected = 3,
}

/// <summary>
/// 未消込の入金。入金消込のバッチが、請求先を特定できなかった・金額が入金残と合わなかった銀行の入金を、本体に預けたもの。
/// 画面で人が請求先と内訳（振込・手数料・差額）を確かめて確定すると、通常の入金として登録される。
/// </summary>
public class UnmatchedReceipt : AuditableEntity
{
    /// <summary>取込元の最大文字数。</summary>
    public const int SourceMaxLength = 100;

    /// <summary>振込人名の最大文字数（銀行の明細は48桁）。</summary>
    public const int PayerNameMaxLength = 100;

    /// <summary>理由・備考の最大文字数。</summary>
    public const int ReasonMaxLength = 200;

    /// <summary>
    /// 送信番号。バッチが、入金明細1行ごとに決める固定の番号（口座と銀行の照会番号から作る）。
    /// 同じ番号は1件しか預けられず、確定のとき、入金の送信番号としても使う（確定の再送で二重に登録しない）。
    /// </summary>
    public Guid SubmissionToken { get; set; }

    /// <summary>取込元の識別（銀行・口座・ファイルなど。画面に出す）。</summary>
    public string Source { get; set; } = string.Empty;

    /// <summary>取込元のファイルの行番号。</summary>
    public int LineNo { get; set; }

    /// <summary>入金日。</summary>
    public DateOnly ReceiptDate { get; set; }

    /// <summary>入金額（円）。</summary>
    public decimal Amount { get; set; }

    /// <summary>振込人名（銀行の明細のとおり）。</summary>
    public string PayerName { get; set; } = string.Empty;

    /// <summary>正規化した振込人名（バッチが、名称カナと比べるためにそろえた形。表示と検索の参考）。</summary>
    public string NormalizedName { get; set; } = string.Empty;

    /// <summary>候補の請求先（得意先の Id。特定できなければ null）。</summary>
    public int? CandidateCustomerId { get; set; }

    /// <summary>入金先の自社の銀行口座（銀行コード・支店コード・口座番号から引き当てた口座。分からなければ null）。</summary>
    public int? BankAccountId { get; set; }

    /// <summary>預けた理由（特定できない、金額が入金残と合わない、など）。</summary>
    public string Reason { get; set; } = string.Empty;

    /// <summary>状態。</summary>
    public UnmatchedReceiptStatus Status { get; set; } = UnmatchedReceiptStatus.Pending;

    /// <summary>確定して登録した入金の Id。</summary>
    public int? ReceiptId { get; set; }

    /// <summary>確定・却下した日時（UTC）。</summary>
    public DateTime? ProcessedAt { get; set; }

    /// <summary>確定・却下したユーザー。</summary>
    public string? ProcessedBy { get; set; }

    /// <summary>却下の理由（確定のときは空）。</summary>
    public string? Note { get; set; }

    /// <summary>確定する（入金として登録済み）。</summary>
    /// <param name="receiptId">登録した入金の Id。</param>
    /// <param name="now">確定した日時（UTC）。</param>
    /// <param name="user">確定したユーザー。</param>
    /// <exception cref="DomainException">すでに確定・却下しているとき（同じ入金の確定の再送で、同じ入金なら何もしない）。</exception>
    public void Confirm(int receiptId, DateTime now, string user)
    {
        if (Status == UnmatchedReceiptStatus.Confirmed && ReceiptId == receiptId)
        {
            return;
        }

        EnsurePending();
        (Status, ReceiptId, ProcessedAt, ProcessedBy) = (UnmatchedReceiptStatus.Confirmed, receiptId, now, user);
    }

    /// <summary>却下する（入金として登録しない）。</summary>
    /// <param name="note">却下の理由。</param>
    /// <param name="now">却下した日時（UTC）。</param>
    /// <param name="user">却下したユーザー。</param>
    /// <exception cref="DomainException">すでに確定・却下しているとき。</exception>
    public void Reject(string? note, DateTime now, string user)
    {
        EnsurePending();
        var trimmed = note?.Trim();
        if (trimmed is { Length: > ReasonMaxLength })
        {
            throw new DomainException($"却下の理由は{ReasonMaxLength}文字以内で入力してください。");
        }

        (Status, Note, ProcessedAt, ProcessedBy) = (UnmatchedReceiptStatus.Rejected, string.IsNullOrEmpty(trimmed) ? null : trimmed, now, user);
    }

    /// <summary>未確定であることを確かめる。</summary>
    private void EnsurePending()
    {
        if (Status != UnmatchedReceiptStatus.Pending)
        {
            throw new DomainException("この入金は、すでに確定または却下されています。");
        }
    }
}

/// <summary>
/// 振込名義。人が確定したときに記憶した「この振込人名は、この請求先」。次回から、名称カナではなく振込名義と一致して特定できる。
/// 振込人名は、銀行の明細のとおりに持つ（表示用）。比べるのは、バッチが正規化した名前なので、一意にするのも正規化した名前。
/// </summary>
public class CustomerPayerAlias : AuditableEntity
{
    /// <summary>振込人名の最大文字数。</summary>
    public const int PayerNameMaxLength = UnmatchedReceipt.PayerNameMaxLength;

    /// <summary>請求先（得意先の Id）。</summary>
    public int CustomerId { get; set; }

    /// <summary>振込人名（銀行の明細のとおり。表示用）。</summary>
    public string PayerName { get; set; } = string.Empty;

    /// <summary>正規化した振込人名（バッチが請求先を特定するときに比べる名前）。一意。</summary>
    public string NormalizedName { get; set; } = string.Empty;
}
