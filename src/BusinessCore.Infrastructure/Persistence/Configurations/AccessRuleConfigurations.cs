using BusinessCore.Domain.Masters;
using BusinessCore.Domain.Permissions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BusinessCore.Infrastructure.Persistence.Configurations;

/// <summary>部署の標準の権限（機能ごと）のテーブル定義。</summary>
internal sealed class DepartmentAccessRuleConfiguration : IEntityTypeConfiguration<DepartmentAccessRule>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<DepartmentAccessRule> builder)
    {
        builder.ToTable("DepartmentAccessRules", t => t.HasComment("部署の標準の権限（機能ごと）"));
        builder.ConfigureAudit();
        builder.HasIndex(p => new { p.DepartmentId, p.Feature }).IsUnique();
        builder.Property(p => p.Feature).HasComment("機能（1=得意先・納入先、2=商品、3=単位・区分、4=部署・社員、5=休日、6=会社、7=受注、8=出荷・売上、9=請求、10=入金、11=仕訳・元帳、12=勘定科目、13=権限設定）");
        builder.Property(p => p.CanView).HasComment("照会できる");
        builder.Property(p => p.CanEdit).HasComment("登録・変更できる");
        builder.Property(p => p.CanCancel).HasComment("取消（無効・削除・赤伝）できる");
        builder.HasOne<Department>().WithMany().HasForeignKey(p => p.DepartmentId).OnDelete(DeleteBehavior.Restrict);
    }
}

/// <summary>社員の権限の上書き（機能ごと）のテーブル定義。</summary>
internal sealed class EmployeeAccessRuleConfiguration : IEntityTypeConfiguration<EmployeeAccessRule>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<EmployeeAccessRule> builder)
    {
        builder.ToTable("EmployeeAccessRules", t => t.HasComment("社員の権限の上書き（機能ごと）"));
        builder.ConfigureAudit();
        builder.HasIndex(p => new { p.EmployeeId, p.Feature }).IsUnique();
        builder.Property(p => p.Feature).HasComment("機能（DepartmentAccessRules と同じ）");
        builder.Property(p => p.CanView).HasComment("照会：空は部署に従う、1は許可、0は禁止");
        builder.Property(p => p.CanEdit).HasComment("登録・変更：空は部署に従う、1は許可、0は禁止");
        builder.Property(p => p.CanCancel).HasComment("取消：空は部署に従う、1は許可、0は禁止");
        builder.HasOne<Employee>().WithMany().HasForeignKey(p => p.EmployeeId).OnDelete(DeleteBehavior.Restrict);
    }
}
