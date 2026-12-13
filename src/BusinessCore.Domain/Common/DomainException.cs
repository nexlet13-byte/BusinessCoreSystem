namespace BusinessCore.Domain.Common;

/// <summary>業務ルール違反を表す例外。画面ではエラーメッセージとして表示する。</summary>
public class DomainException : Exception
{
    /// <summary>メッセージなしで例外を作る。</summary>
    public DomainException()
    {
    }

    /// <summary>メッセージを指定して例外を作る。</summary>
    /// <param name="message">画面に表示するエラーメッセージ。</param>
    public DomainException(string message)
        : base(message)
    {
    }

    /// <summary>原因の例外を指定して例外を作る。</summary>
    /// <param name="message">画面に表示するエラーメッセージ。</param>
    /// <param name="innerException">原因となった例外。</param>
    public DomainException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
