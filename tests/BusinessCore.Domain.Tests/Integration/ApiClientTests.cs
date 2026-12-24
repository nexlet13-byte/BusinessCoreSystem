using BusinessCore.Domain.Integration;

namespace BusinessCore.Domain.Tests.Integration;

public class ApiClientTests
{
    private static readonly DateOnly Today = new(2026, 12, 23);

    [Fact]
    public void 失効も期限もなければ使える()
    {
        Assert.True(new ApiClient().IsUsableOn(Today));
    }

    [Fact]
    public void 有効期限の当日までは使え翌日からは使えない()
    {
        var client = new ApiClient { ExpiresOn = Today };

        Assert.True(client.IsUsableOn(Today));
        Assert.True(client.IsUsableOn(Today.AddDays(-1)));
        Assert.False(client.IsUsableOn(Today.AddDays(1)));
    }

    [Fact]
    public void 失効したら期限内でも使えない()
    {
        var client = new ApiClient { RevokedAt = new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc), ExpiresOn = Today.AddYears(1) };

        Assert.False(client.IsUsableOn(Today));
    }

    [Fact]
    public void 権限の行は許可の組み合わせにできる()
    {
        var rule = new ApiClientAccessRule { CanView = true, CanEdit = true };

        Assert.Equal(new BusinessCore.Domain.Permissions.PermissionSet(true, true, false), rule.ToSet());
    }
}
