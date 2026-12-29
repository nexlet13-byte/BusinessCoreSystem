using BusinessCore.Domain.Accounting;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BusinessCore.Infrastructure.Persistence.Configurations;

/// <summary>給与・預り金の仕訳の記録のテーブル定義。</summary>
internal sealed class PayrollPostingConfiguration : IEntityTypeConfiguration<PayrollPosting>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<PayrollPosting> builder)
    {
        builder.ToTable("PayrollPostings", t => t.HasComment("勤怠システムから送られた給与・預り金の仕訳の記録（二重登録の防止）"));
        builder.ConfigureAudit();

        builder.HasIndex(p => p.Token).IsUnique().HasDatabaseName("IX_PayrollPostings_Token");
        // 同じ月の給与は、取り消されていない記録を1つだけ（別の送信番号での二重計上を防ぐ）。
        builder.HasIndex(p => p.PayrollMonth).IsUnique().HasFilter("[Kind] = 1 AND [Status] = 1").HasDatabaseName("IX_PayrollPostings_ActiveMonth");
        builder.Property(p => p.Token).HasComment("勤怠システムが付けた送信番号");
        builder.Property(p => p.Kind).HasComment("種類（1=給与の支給、2=預り金の納付）");
        builder.Property(p => p.Signature).HasMaxLength(300).HasComment("送信の内容を表す文字列（同じ送信番号で内容が違う再送を見分ける）");
        builder.Property(p => p.PayrollMonth).HasComment("対象月の初日（給与のみ）");
        builder.Property(p => p.PostingDate).HasComment("仕訳の日付（給与は支給日、納付は納付日）");
        builder.Property(p => p.Status).HasComment("状態（1=有効、9=取消）");
        builder.Property(p => p.JournalEntryId).HasComment("主な仕訳（給与は支給の仕訳、納付は納付の仕訳）");
        builder.Property(p => p.EmployerJournalEntryId).HasComment("会社負担の仕訳（給与のみ）");
        builder.Property(p => p.CancelJournalEntryId).HasComment("主な仕訳の取消の赤仕訳");
        builder.Property(p => p.CancelEmployerJournalEntryId).HasComment("会社負担の仕訳の取消の赤仕訳");

        builder.HasOne(p => p.JournalEntry).WithOne().HasForeignKey<PayrollPosting>(p => p.JournalEntryId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne(p => p.EmployerJournalEntry).WithOne().HasForeignKey<PayrollPosting>(p => p.EmployerJournalEntryId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne(p => p.CancelJournalEntry).WithOne().HasForeignKey<PayrollPosting>(p => p.CancelJournalEntryId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne(p => p.CancelEmployerJournalEntry).WithOne().HasForeignKey<PayrollPosting>(p => p.CancelEmployerJournalEntryId).OnDelete(DeleteBehavior.Restrict);
    }
}
