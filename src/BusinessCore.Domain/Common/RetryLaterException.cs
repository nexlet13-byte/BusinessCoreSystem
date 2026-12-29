namespace BusinessCore.Domain.Common;

/// <summary>
/// 一時的な事情（残高や在庫の再計算中など）で、いまは保存できないことを表す例外。入力の誤りではないので、しばらくしてから同じ内容でやり直せる。
/// 既存の画面・API は <see cref="DomainException"/> として扱う（これまでと同じ表示）。給与仕訳の API は、再試行できる 503 で返す。
/// </summary>
public class RetryLaterException : DomainException
{
    /// <summary>メッセージなしで例外を作る。</summary>
    public RetryLaterException()
    {
    }

    /// <summary>メッセージを指定して例外を作る。</summary>
    /// <param name="message">利用者向けのエラーメッセージ。</param>
    public RetryLaterException(string message)
        : base(message)
    {
    }

    /// <summary>原因の例外を指定して例外を作る。</summary>
    /// <param name="message">利用者向けのエラーメッセージ。</param>
    /// <param name="innerException">原因となった例外。</param>
    public RetryLaterException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
