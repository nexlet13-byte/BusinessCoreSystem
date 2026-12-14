using System.Text.Encodings.Web;
using System.Text.Json;

namespace BusinessCore.Application.Reports;

/// <summary>
/// 帳票に印字するマスタの内容。納品書は出荷した時点、請求書は締めた時点の内容を、伝票と請求書に保存しておき、
/// 後でマスタを変えても同じ内容で再発行できるようにする。
/// </summary>
/// <param name="Issuer">発行者（会社）。</param>
/// <param name="BankAccount">振込先。</param>
/// <param name="CustomerCode">得意先コード。</param>
/// <param name="CustomerName">得意先名。</param>
/// <param name="Honorific">敬称。</param>
/// <param name="CustomerPostalCode">得意先の郵便番号。</param>
/// <param name="CustomerAddress">得意先の住所。</param>
/// <param name="StaffName">担当者名。</param>
/// <param name="StaffBox">担当者印の枠を出すか。</param>
/// <param name="CompanySealImageId">社印の画像の Id。</param>
/// <param name="StaffSealImageId">担当者印の画像の Id。</param>
/// <param name="CustomerNames">請求書に載せる、請求先と違う得意先（支店など）の名称。</param>
/// <param name="ProductCodes">納品書に載せる商品コード。</param>
public sealed record PrintSnapshot(
    DeliveryNoteIssuer Issuer, string? BankAccount,
    string CustomerCode, string CustomerName, string Honorific, string? CustomerPostalCode, string? CustomerAddress,
    string? StaffName, bool StaffBox, int? CompanySealImageId, int? StaffSealImageId,
    IReadOnlyDictionary<int, string> CustomerNames, IReadOnlyDictionary<int, string> ProductCodes)
{
    private static readonly JsonSerializerOptions Options = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <summary>保存する文字列にする。</summary>
    /// <returns>JSON の文字列。</returns>
    public string ToJson() => JsonSerializer.Serialize(this, Options);

    /// <summary>保存した文字列から読み込む。</summary>
    /// <param name="json">JSON の文字列。</param>
    /// <returns>保存した内容。保存していなければ null。</returns>
    public static PrintSnapshot? Parse(string? json)
        => string.IsNullOrEmpty(json) ? null : JsonSerializer.Deserialize<PrintSnapshot>(json, Options);
}
