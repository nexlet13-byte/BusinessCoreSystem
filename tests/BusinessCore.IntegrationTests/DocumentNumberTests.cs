using System.Globalization;
using BusinessCore.Application.Abstractions;
using BusinessCore.Application.Common;
using Microsoft.Extensions.DependencyInjection;

namespace BusinessCore.IntegrationTests;

/// <summary>伝票番号の採番（接頭辞2文字＋数字8桁の固定桁）の確認。</summary>
public class DocumentNumberTests(BusinessCoreWebFactory factory) : IntegrationTestBase(factory), IClassFixture<BusinessCoreWebFactory>
{
    [Theory]
    [InlineData(DocumentType.SalesOrder, "SO")]
    [InlineData(DocumentType.SalesSlip, "SL")]
    [InlineData(DocumentType.Journal, "JE")]
    [InlineData(DocumentType.Invoice, "IV")]
    [InlineData(DocumentType.Receipt, "RC")]
    public async Task 番号は接頭辞と8桁の固定桁で増えていき文字列でも番号の順に並ぶ(DocumentType type, string prefix)
    {
        var numbers = new List<string>();
        for (var i = 0; i < 3; i++)
        {
            numbers.Add(await WithAsync(sp => sp.GetRequiredService<IDocumentNumberGenerator>().NextAsync(type)));
        }

        Assert.All(numbers, n => Assert.Matches($"^{prefix}[0-9]{{8}}$", n));
        Assert.Equal(numbers.OrderBy(n => n, StringComparer.Ordinal), numbers);
        Assert.Equal(numbers.Count, numbers.Distinct().Count());
        // 数字の部分は、番号を取るたびに増える。
        var values = numbers.Select(n => long.Parse(n[2..], CultureInfo.InvariantCulture)).ToList();
        Assert.True(values[0] < values[1] && values[1] < values[2]);
    }

    [Fact]
    public void 番号の上限を超える数字はエラーにして上限ちょうどは発行できる()
    {
        Assert.Equal("SL99999999", DocumentNumbers.Format("SL", 99_999_999));
        Assert.Equal("SL00000001", DocumentNumbers.Format("SL", 1));
        Assert.Throws<InvalidOperationException>(() => DocumentNumbers.Format("SL", 100_000_000));
    }

    [Theory]
    [InlineData("SL000123", "SL00000123")]
    [InlineData("SL1234567", "SL01234567")]
    [InlineData("RC000001", "RC00000001")]
    [InlineData("SL00000123", "SL00000123")]
    [InlineData("SL123", "SL123")]
    [InlineData("C000123", "C000123")]
    [InlineData("ABC", "ABC")]
    public void 以前の6桁と7桁の番号は検索の入力のときに8桁に直す(string input, string expected)
        => Assert.Equal(expected, DocumentNumbers.Upgrade(input));
}
