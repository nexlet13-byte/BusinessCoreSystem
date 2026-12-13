using BusinessCore.Domain.Common;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BusinessCore.Infrastructure.Persistence.Configurations;

/// <summary>監査項目の共通のテーブル定義。</summary>
internal static class AuditableEntityConfiguration
{
    /// <summary>監査項目と行バージョンの共通設定。</summary>
    /// <typeparam name="T">エンティティの型。</typeparam>
    /// <param name="builder">エンティティの型の設定。</param>
    public static void ConfigureAudit<T>(this EntityTypeBuilder<T> builder)
        where T : AuditableEntity
    {
        builder.Property(e => e.CreatedBy).HasMaxLength(256).IsRequired();
        builder.Property(e => e.UpdatedBy).HasMaxLength(256);
        builder.Property(e => e.RowVersion).IsRowVersion();
    }
}
