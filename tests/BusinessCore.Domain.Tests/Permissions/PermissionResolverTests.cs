using BusinessCore.Domain.Common;
using BusinessCore.Domain.Permissions;

namespace BusinessCore.Domain.Tests.Permissions;

public class PermissionResolverTests
{
    private const PermissionFeature Orders = PermissionFeature.SalesOrders;

    [Fact]
    public void 部署の権限がそのまま使われる()
    {
        var set = PermissionResolver.Resolve(Orders, new PermissionSet(true, true, false), null);

        Assert.Equal(new PermissionSet(true, true, false), set);
    }

    [Fact]
    public void 登録や取消を許可すると照会も許可になる()
    {
        Assert.True(PermissionResolver.Resolve(Orders, new PermissionSet(false, true, false), null).View);
        Assert.True(PermissionResolver.Resolve(Orders, new PermissionSet(false, false, true), null).View);
    }

    [Fact]
    public void 社員の禁止は部署の許可に勝つ()
    {
        var set = PermissionResolver.Resolve(Orders, PermissionSet.Full, new PermissionOverride(null, null, false));

        Assert.Equal(new PermissionSet(true, true, false), set);
    }

    [Fact]
    public void 社員の許可は部署の禁止に勝つ()
    {
        var set = PermissionResolver.Resolve(Orders, new PermissionSet(true, false, false), new PermissionOverride(null, true, null));

        Assert.Equal(new PermissionSet(true, true, false), set);
    }

    [Fact]
    public void 照会の禁止は部署の権限があとから変わってもその機能をまるごと使えなくする()
    {
        var over = new PermissionOverride(false, null, null);

        Assert.Equal(PermissionSet.None, PermissionResolver.Resolve(Orders, new PermissionSet(true, false, false), over));
        Assert.Equal(PermissionSet.None, PermissionResolver.Resolve(Orders, new PermissionSet(true, true, true), over));
    }

    [Fact]
    public void 部署に従う設定は部署と同じになる()
    {
        var department = new PermissionSet(true, true, false);

        Assert.Equal(department, PermissionResolver.Resolve(Orders, department, new PermissionOverride(null, null, null)));
    }

    [Fact]
    public void 部署のない社員は上書きで許可した分だけ使える()
    {
        Assert.Equal(PermissionSet.None, PermissionResolver.Resolve(Orders, null, null));
        Assert.Equal(new PermissionSet(true, false, false), PermissionResolver.Resolve(Orders, null, new PermissionOverride(true, null, null)));
    }

    [Fact]
    public void 設定できない操作は許可されない()
    {
        // 勘定科目には登録も取消もない。
        var set = PermissionResolver.Resolve(PermissionFeature.Accounts, PermissionSet.Full, null);

        Assert.Equal(new PermissionSet(true, false, false), set);
        Assert.Equal(new PermissionSet(true, true, false), PermissionResolver.Resolve(PermissionFeature.Company, PermissionSet.Full, null));
    }

    [Fact]
    public void 管理者はすべての機能で設定できる操作をすべて使える()
    {
        var full = PermissionResolver.Full();

        Assert.Equal(PermissionFeatures.All.Count, full.Count);
        Assert.All(PermissionFeatures.All, f =>
        {
            foreach (var level in Enum.GetValues<PermissionLevel>())
            {
                Assert.Equal(PermissionFeatures.Supports(f, level), full[f].Allows(level));
            }
        });
    }

    [Fact]
    public void すべての機能の権限をまとめて決められる()
    {
        var all = PermissionResolver.ResolveAll(
            new Dictionary<PermissionFeature, PermissionSet> { [Orders] = new(true, true, true) },
            new Dictionary<PermissionFeature, PermissionOverride> { [Orders] = new(null, null, false) });

        Assert.Equal(new PermissionSet(true, true, false), all[Orders]);
        Assert.Equal(PermissionSet.None, all[PermissionFeature.Receipts]);
    }

    [Fact]
    public void 照会を禁止しながら登録や取消を明示的に許可する設定は受け付けない()
    {
        Assert.Throws<DomainException>(() => PermissionResolver.ValidateEmployee(Orders, new PermissionOverride(false, true, null)));
        Assert.Throws<DomainException>(() => PermissionResolver.ValidateEmployee(Orders, new PermissionOverride(false, null, true)));

        // 部署から受け継ぐ分は、照会の禁止が優先されるので問わない。
        PermissionResolver.ValidateEmployee(Orders, new PermissionOverride(false, null, null));
        PermissionResolver.ValidateEmployee(Orders, new PermissionOverride(false, false, false));
    }

    [Fact]
    public void 設定できない操作の許可は受け付けない()
    {
        Assert.Throws<DomainException>(() => PermissionResolver.ValidateDepartment(PermissionFeature.Accounts, new PermissionSet(true, true, false)));
        Assert.Throws<DomainException>(() => PermissionResolver.ValidateEmployee(PermissionFeature.Company, new PermissionOverride(null, null, true)));
        PermissionResolver.ValidateDepartment(PermissionFeature.Accounts, new PermissionSet(true, false, false));
    }

    [Fact]
    public void 機能ごとの表示名がそろっている()
    {
        Assert.All(PermissionFeatures.All, f => Assert.DoesNotContain(f.ToString(), PermissionFeatures.Label(f), StringComparison.Ordinal));
    }
}
