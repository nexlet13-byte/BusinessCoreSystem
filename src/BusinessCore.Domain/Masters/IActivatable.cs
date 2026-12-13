namespace BusinessCore.Domain.Masters;

/// <summary>無効にできるマスタ（論理削除）。無効なマスタは、新しい伝票では選べないが、過去の伝票では表示できる。</summary>
public interface IActivatable
{
    /// <summary>有効かどうか。無効にしたマスタは、新しい伝票では選べない。</summary>
    bool IsActive { get; set; }
}
