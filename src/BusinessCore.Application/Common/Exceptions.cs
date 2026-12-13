namespace BusinessCore.Application.Common;

/// <summary>対象のデータが見つからない。</summary>
public class NotFoundException : Exception
{
    /// <summary>メッセージなしで例外を作る。</summary>
    public NotFoundException()
    {
    }

    /// <summary>メッセージを指定して例外を作る。</summary>
    /// <param name="message">エラーメッセージ。</param>
    public NotFoundException(string message)
        : base(message)
    {
    }

    /// <summary>原因の例外を指定して例外を作る。</summary>
    /// <param name="message">エラーメッセージ。</param>
    /// <param name="innerException">原因となった例外。</param>
    public NotFoundException(string message, Exception innerException)
        : base(message, innerException)
    {
    }

    /// <summary>型と識別子から「見つかりません」の例外を作る。</summary>
    /// <typeparam name="T">対象の型。</typeparam>
    /// <param name="key">探した識別子。</param>
    /// <returns>作成した例外。</returns>
    public static NotFoundException For<T>(object key) => new($"{typeof(T).Name}（{key}）が見つかりません。");
}

/// <summary>他のユーザーが先に更新していた（楽観ロックの競合）。</summary>
public class ConcurrencyException : Exception
{
    /// <summary>既定のメッセージで例外を作る。</summary>
    public ConcurrencyException()
        : base("他のユーザーが先に更新しました。画面を開き直してから、もう一度操作してください。")
    {
    }

    /// <summary>メッセージを指定して例外を作る。</summary>
    /// <param name="message">エラーメッセージ。</param>
    public ConcurrencyException(string message)
        : base(message)
    {
    }

    /// <summary>原因の例外を指定して例外を作る。</summary>
    /// <param name="message">エラーメッセージ。</param>
    /// <param name="innerException">原因となった例外。</param>
    public ConcurrencyException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
