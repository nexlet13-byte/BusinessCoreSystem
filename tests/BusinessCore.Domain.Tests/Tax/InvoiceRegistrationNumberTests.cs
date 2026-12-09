using BusinessCore.Domain.Tax;

namespace BusinessCore.Domain.Tests.Tax;

public class InvoiceRegistrationNumberTests
{
    [Theory]
    [InlineData("T1234567890123", true)]
    [InlineData("1234567890123", false)]
    [InlineData("T123456789012", false)]
    [InlineData("T12345678901234", false)]
    [InlineData("t1234567890123", false)]
    [InlineData(null, false)]
    public void 登録番号はTと13桁の数字(string? value, bool expected)
    {
        Assert.Equal(expected, InvoiceRegistrationNumber.IsValid(value));
    }

    [Theory]
    [InlineData("Ｔ１２３４５６７８９０１２３", "T1234567890123")]
    [InlineData("T-1234-5678-9012-3", "T1234567890123")]
    [InlineData("t 1234567890123", "T1234567890123")]
    public void 全角や区切り文字を正規化する(string input, string expected)
    {
        Assert.Equal(expected, InvoiceRegistrationNumber.Normalize(input));
    }

    [Theory]
    [InlineData("T1234567890123X")]
    [InlineData("TEL1234567890123")]
    [InlineData("T123456789O0123")]
    public void 空白とハイフン以外の文字は取り除かず登録番号として通さない(string input)
    {
        Assert.False(InvoiceRegistrationNumber.IsValid(InvoiceRegistrationNumber.Normalize(input)));
    }
}
