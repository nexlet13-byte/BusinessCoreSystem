using BusinessCore.Domain.Accounting;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BusinessCore.Infrastructure.Persistence.Configurations;

/// <summary>月次残高のテーブル定義。得意先への関係は張らない（CustomerId = 0 が「補助なし」のため）。</summary>
internal sealed class MonthlyBalanceConfiguration : IEntityTypeConfiguration<MonthlyBalance>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<MonthlyBalance> builder)
    {
        builder.ToTable("MonthlyBalances", t =>
        {
            t.HasComment("月次残高（月×勘定科目×補助（得意先・仕入先）の借方計・貸方計。仕訳から求められる集計）");
            t.HasCheckConstraint("CK_MonthlyBalances_MonthStart", "DAY([MonthStart]) = 1");
            t.HasCheckConstraint("CK_MonthlyBalances_OneSubledger", "[CustomerId] = 0 OR [SupplierId] = 0");
        });
        builder.HasKey(b => b.Id).IsClustered(false);
        builder.HasOne<Account>().WithMany().HasForeignKey(b => b.AccountId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(b => new { b.AccountId, b.CustomerId, b.SupplierId, b.MonthStart }).IsUnique().IsClustered();
        builder.Property(b => b.MonthStart).HasColumnType("date").HasComment("月初の日付（毎月1日）");
        builder.Property(b => b.AccountId).HasComment("勘定科目");
        builder.Property(b => b.CustomerId).HasComment("補助の得意先（0=補助なし）");
        builder.Property(b => b.SupplierId).HasComment("補助の仕入先（0=補助なし）");
        builder.Property(b => b.Debit).HasPrecision(18, 0).HasComment("その月の借方の合計（赤仕訳のマイナスを含む）");
        builder.Property(b => b.Credit).HasPrecision(18, 0).HasComment("その月の貸方の合計（赤仕訳のマイナスを含む）");
    }
}
