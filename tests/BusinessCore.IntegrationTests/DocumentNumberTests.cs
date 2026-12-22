using System.Text.RegularExpressions;
using BusinessCore.Application.Abstractions;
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
        // 数字の部分が1ずつ増える（同じ種類の番号は、このテストの間は他から採番されない前提ではなく、増える向きだけを見る）。
        var values = numbers.Select(n => long.Parse(Regex.Replace(n, "^[A-Z]{2}", string.Empty), System.Globalization.CultureInfo.InvariantCulture)).ToList();
        Assert.True(values[0] < values[1] && values[1] < values[2]);
    }
}
