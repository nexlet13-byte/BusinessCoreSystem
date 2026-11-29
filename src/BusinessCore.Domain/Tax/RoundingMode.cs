using System.ComponentModel.DataAnnotations;

namespace BusinessCore.Domain.Tax;

/// <summary>1円未満の端数処理方法。</summary>
public enum RoundingMode
{
    [Display(Name = "切り捨て")]
    Floor = 1,

    [Display(Name = "四捨五入")]
    HalfUp = 2,

    [Display(Name = "切り上げ")]
    Ceiling = 3,
}

public static class Rounding
{
    /// <summary>金額を円単位に端数処理する。マイナス（赤伝）は絶対値で処理してから符号を戻す。</summary>
    public static decimal ToYen(decimal amount, RoundingMode mode)
    {
        var sign = Math.Sign(amount);
        var abs = Math.Abs(amount);
        var rounded = mode switch
        {
            RoundingMode.Floor => Math.Floor(abs),
            RoundingMode.HalfUp => Math.Round(abs, 0, MidpointRounding.AwayFromZero),
            RoundingMode.Ceiling => Math.Ceiling(abs),
            _ => throw new ArgumentOutOfRangeException(nameof(mode), mode, null),
        };
        return sign * rounded;
    }
}
