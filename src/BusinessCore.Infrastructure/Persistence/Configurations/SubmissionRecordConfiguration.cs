using BusinessCore.Domain.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BusinessCore.Infrastructure.Persistence.Configurations;

/// <summary>登録の送信の記録（二重登録の防止）のテーブル定義。</summary>
internal sealed class SubmissionRecordConfiguration : IEntityTypeConfiguration<SubmissionRecord>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<SubmissionRecord> builder)
    {
        builder.ToTable("SubmissionRecords", t => t.HasComment("登録の送信の記録（二重登録の防止）"));
        builder.ConfigureAudit();
        builder.HasIndex(r => r.Token).IsUnique();
        builder.Property(r => r.Token).HasComment("登録画面ごとの送信番号");
        builder.Property(r => r.Kind).HasComment("種類（1=受注、2=出荷・売上、3=入金、4=開始在庫、5=発注）");
        builder.Property(r => r.DocumentNumber).HasMaxLength(20).HasComment("登録した伝票の番号");
    }
}
