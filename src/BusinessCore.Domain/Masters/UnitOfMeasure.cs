namespace BusinessCore.Domain.Masters;

/// <summary>単位マスタ（個、箱、kg など）。</summary>
public class UnitOfMeasure : CodeMaster
{
    /// <summary>単位名の上限。伝票の明細にも保存するため短くする。</summary>
    public const int NameMaxLength = 10;
}
