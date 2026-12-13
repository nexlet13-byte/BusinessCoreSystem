namespace BusinessCore.Application.Abstractions;

/// <summary>郵便番号から住所を引く。データの持ち方はインフラ側にある。</summary>
public interface IPostalAddressLookup
{
    /// <summary>7桁の郵便番号（ハイフンや全角でもよい）に対応する住所。見つからなければ null。</summary>
    /// <param name="postalCode">郵便番号。</param>
    /// <returns>住所（見つからなければ null）。</returns>
    string? Find(string? postalCode);
}
