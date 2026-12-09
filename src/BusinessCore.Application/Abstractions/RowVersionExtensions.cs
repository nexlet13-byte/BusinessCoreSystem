using BusinessCore.Application.Common;

namespace BusinessCore.Application.Abstractions;

public static class RowVersionExtensions
{
    /// <summary>
    /// 画面から戻ってきた行バージョン（Base64）を、楽観ロックの元の値として設定する。
    /// 空なら確認しない（バッチやデモデータの作成など、画面を通さない呼び出し）。形式が正しくない値は、更新の競合として扱う（500 にしない）。
    /// </summary>
    public static void SetOriginalRowVersion<TEntity>(this IAppDbContext db, TEntity entity, string? rowVersion)
        where TEntity : class
    {
        ArgumentNullException.ThrowIfNull(db);
        if (string.IsNullOrEmpty(rowVersion))
        {
            return;
        }

        byte[] bytes;
        try
        {
            bytes = Convert.FromBase64String(rowVersion);
        }
        catch (FormatException)
        {
            throw new ConcurrencyException("画面の情報が正しくありません。画面を開き直してから、もう一度操作してください。");
        }

        db.SetOriginalRowVersion(entity, bytes);
    }
}
