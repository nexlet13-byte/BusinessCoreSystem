namespace BusinessCore.Domain.Common;

/// <summary>業務ルール違反を表す例外。画面ではエラーメッセージとして表示する。</summary>
public class DomainException : Exception
{
    public DomainException()
    {
    }

    public DomainException(string message)
        : base(message)
    {
    }

    public DomainException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
