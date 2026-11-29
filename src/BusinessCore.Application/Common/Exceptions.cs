namespace BusinessCore.Application.Common;

/// <summary>対象のデータが見つからない。</summary>
public class NotFoundException : Exception
{
    public NotFoundException()
    {
    }

    public NotFoundException(string message)
        : base(message)
    {
    }

    public NotFoundException(string message, Exception innerException)
        : base(message, innerException)
    {
    }

    public static NotFoundException For<T>(object key) => new($"{typeof(T).Name}（{key}）が見つかりません。");
}

/// <summary>他のユーザーが先に更新していた（楽観ロックの競合）。</summary>
public class ConcurrencyException : Exception
{
    public ConcurrencyException()
        : base("他のユーザーが先に更新しました。画面を開き直してから、もう一度操作してください。")
    {
    }

    public ConcurrencyException(string message)
        : base(message)
    {
    }

    public ConcurrencyException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
