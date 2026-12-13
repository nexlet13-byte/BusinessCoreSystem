using System.IO.Compression;
using System.Text;
using BusinessCore.Application.Abstractions;

namespace BusinessCore.Infrastructure.Addresses;

/// <summary>
/// 同梱した日本郵便の郵便番号データから住所を引く。最初に使うときに読み込み、メモリに持つ。
/// データの更新は tools/build-postal-data.js で作り直して差し替える。
/// </summary>
public sealed class PostalAddressLookup : IPostalAddressLookup
{
    private readonly Lazy<Dictionary<string, string>> _addresses = new(Load);

    /// <inheritdoc/>
    public string? Find(string? postalCode)
    {
        var digits = new string((postalCode ?? string.Empty).Normalize(NormalizationForm.FormKC).Where(char.IsAsciiDigit).ToArray());
        return digits.Length == 7 ? _addresses.Value.GetValueOrDefault(digits) : null;
    }

    /// <summary>郵便番号と住所の対応表を読み込む。</summary>
    /// <returns>郵便番号ごとの住所。</returns>
    private static Dictionary<string, string> Load()
    {
        var assembly = typeof(PostalAddressLookup).Assembly;
        var name = assembly.GetManifestResourceNames().Single(n => n.EndsWith("postal-codes.tsv.gz", StringComparison.Ordinal));
        using var reader = new StreamReader(
            new GZipStream(assembly.GetManifestResourceStream(name)!, CompressionMode.Decompress), Encoding.UTF8);

        var addresses = new Dictionary<string, string>(StringComparer.Ordinal);
        while (reader.ReadLine() is { } line)
        {
            var tab = line.IndexOf('\t', StringComparison.Ordinal);
            addresses[line[..tab]] = line[(tab + 1)..];
        }

        return addresses;
    }
}
