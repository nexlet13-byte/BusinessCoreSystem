namespace BusinessCore.Domain.Masters;

/// <summary>無効にできるマスタ（論理削除）。無効なマスタは、新しい伝票では選べないが、過去の伝票では表示できる。</summary>
public interface IActivatable
{
    bool IsActive { get; set; }
}
