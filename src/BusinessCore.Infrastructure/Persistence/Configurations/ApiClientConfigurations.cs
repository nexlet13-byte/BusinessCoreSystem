using BusinessCore.Domain.Integration;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BusinessCore.Infrastructure.Persistence.Configurations;

/// <summary>連携用アカウント（API トークン）のテーブル定義。</summary>
internal sealed class ApiClientConfiguration : IEntityTypeConfiguration<ApiClient>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<ApiClient> builder)
    {
        builder.ToTable("ApiClients", t => t.HasComment("連携用アカウント（外部のプログラムが API トークンで本体の API を呼ぶ身元）"));
        builder.ConfigureAudit();
        builder.Property(c => c.Name).HasMaxLength(ApiClient.NameMaxLength).IsRequired().HasComment("連携名（監査項目には api:連携名 と記録される）");
        builder.Property(c => c.TokenHash).HasMaxLength(Domain.Integration.ApiToken.HashLength).IsUnicode(false).IsFixedLength().IsRequired()
            .HasComment("API トークンの SHA-256（16進）。トークンそのものは保存しない");
        builder.Property(c => c.TokenPrefix).HasMaxLength(Domain.Integration.ApiToken.DisplayLength).IsUnicode(false).IsRequired()
            .HasComment("トークンの先頭部分（一覧での見分け用。認証には使えない）");
        builder.Property(c => c.ExpiresOn).HasComment("有効期限（この日の終わりまで。空は期限なし）");
        builder.Property(c => c.RevokedAt).HasComment("失効した日時（UTC。空は失効していない）");
        builder.Property(c => c.LastUsedAt).HasComment("最後に使われた日時（UTC。更新は1分に1回まで）");
        builder.HasIndex(c => c.Name).IsUnique();
        builder.HasIndex(c => c.TokenHash).IsUnique();
    }
}

/// <summary>連携用アカウントの権限のテーブル定義。</summary>
internal sealed class ApiClientAccessRuleConfiguration : IEntityTypeConfiguration<ApiClientAccessRule>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<ApiClientAccessRule> builder)
    {
        builder.ToTable("ApiClientAccessRules", t => t.HasComment("連携用アカウントの権限（機能ごと）。許可のない機能は行を持たない"));
        builder.ConfigureAudit();
        builder.HasIndex(p => new { p.ApiClientId, p.Feature }).IsUnique();
        builder.Property(p => p.Feature).HasComment("機能（DepartmentAccessRules と同じ）");
        builder.Property(p => p.CanView).HasComment("照会できる");
        builder.Property(p => p.CanEdit).HasComment("登録・変更できる");
        builder.Property(p => p.CanCancel).HasComment("取消できる");
        builder.HasOne<ApiClient>().WithMany().HasForeignKey(p => p.ApiClientId).OnDelete(DeleteBehavior.Restrict);
    }
}
