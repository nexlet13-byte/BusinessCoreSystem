using BusinessCore.Domain.Integration;

namespace BusinessCore.Domain.Tests.Integration;

public class ApiTokenTests
{
    [Fact]
    public void 作ったトークンは形が正しく毎回違う()
    {
        var tokens = Enumerable.Range(0, 50).Select(_ => ApiToken.Generate()).ToList();

        Assert.All(tokens, t => Assert.True(ApiToken.LooksValid(t), t));
        Assert.Equal(tokens.Count, tokens.Distinct().Count());
        Assert.All(tokens, t => Assert.StartsWith("bcs_", t, StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("bcs_")]
    [InlineData("bcs_短い")]
    [InlineData("xxx_AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA")]
    [InlineData("bcs_AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA!")]
    [InlineData("bcs_AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA")]
    public void 形の違うトークンは受け付けない(string? token)
    {
        Assert.False(ApiToken.LooksValid(token));
    }

    [Fact]
    public void ハッシュは同じトークンなら同じで64桁の16進になる()
    {
        var token = ApiToken.Generate();

        Assert.Equal(ApiToken.Hash(token), ApiToken.Hash(token));
        Assert.Equal(ApiToken.HashLength, ApiToken.Hash(token).Length);
        Assert.Matches("^[0-9a-f]{64}$", ApiToken.Hash(token));
        Assert.NotEqual(ApiToken.Hash(token), ApiToken.Hash(ApiToken.Generate()));
        Assert.DoesNotContain(token, ApiToken.Hash(token), StringComparison.Ordinal);
    }

    [Fact]
    public void 先頭部分だけを表示用に取り出す()
    {
        Assert.Equal("bcs_AbCd", ApiToken.DisplayPrefix("bcs_AbCdEfGh"));
        Assert.Equal("ab", ApiToken.DisplayPrefix("ab"));
    }
}
