namespace BusinessCore.Domain.Common;

/// <summary>二重登録を防ぐ対象の種類。</summary>
public enum SubmissionKind
{
    SalesOrder = 1,
    SalesSlip = 2,
    Receipt = 3,
}

/// <summary>
/// 登録の送信の記録。登録画面を開くたびに発行する送信番号を、伝票と同じ保存で記録する。
/// 同じ送信番号の2回目の送信は、登録せずに、登録済みの伝票を返す（二重登録の防止）。
/// </summary>
public class SubmissionRecord : AuditableEntity
{
    public Guid Token { get; set; }

    public SubmissionKind Kind { get; set; }

    /// <summary>登録した伝票の番号。</summary>
    public string DocumentNumber { get; set; } = string.Empty;
}
