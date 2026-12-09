using BusinessCore.Domain.Tax;

namespace BusinessCore.Domain.Tests.Tax;

public class InvoiceRegistrationNumberTests
{
    [Theory]
    [InlineData("T7123456789012", true)]
    [InlineData("T9000000000000", true)]
    [InlineData("T1234567890123", false)]
    [InlineData("7123456789012", false)]
    [InlineData("T712345678901", false)]
    [InlineData("T71234567890123", false)]
    [InlineData("t7123456789012", false)]
    [InlineData(null, false)]
    public void 登録番号はTと13桁の数字(string? value, bool expected)
    {
        Assert.Equal(expected, InvoiceRegistrationNumber.IsValid(value));
    }

    [Theory]
    [InlineData("Ｔ７１２３４５６７８９０１２", "T7123456789012")]
    [InlineData("T-7123-4567-8901-2", "T7123456789012")]
    [InlineData("t 7123456789012", "T7123456789012")]
    public void 全角や区切り文字を正規化する(string input, string expected)
    {
        Assert.Equal(expected, InvoiceRegistrationNumber.Normalize(input));
    }

    [Theory]
    [InlineData("T7123456789012X")]
    [InlineData("TEL7123456789012")]
    [InlineData("T712345678O9012")]
    public void 空白とハイフン以外の文字は取り除かず登録番号として通さない(string input)
    {
        Assert.False(InvoiceRegistrationNumber.IsValid(InvoiceRegistrationNumber.Normalize(input)));
    }
}
