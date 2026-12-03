namespace BusinessCore.Web.Models;

/// <summary>画面に出す数量。基準単位の数量を、伝票の単位か基準単位で表示する（切り替えは画面のスイッチ）。</summary>
public sealed record QtyCell(decimal BaseQuantity, decimal ConversionQuantity, string Unit, string BaseUnit);
