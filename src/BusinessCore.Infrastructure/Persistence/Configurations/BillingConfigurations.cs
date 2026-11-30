using BusinessCore.Domain.Billing;
using BusinessCore.Domain.Masters;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BusinessCore.Infrastructure.Persistence.Configurations;

internal sealed class ReceiptConfiguration : IEntityTypeConfiguration<Receipt>
{
    public void Configure(EntityTypeBuilder<Receipt> builder)
    {
        builder.ToTable("Receipts", t => t.HasComment("入金"));
        builder.ConfigureAudit();

        builder.HasIndex(r => r.ReceiptNumber).IsUnique();
        builder.HasIndex(r => new { r.CustomerId, r.ReceiptDate });
        builder.Property(r => r.ReceiptNumber).HasMaxLength(10).IsRequired().HasComment("入金番号");
        builder.Property(r => r.CustomerId).HasComment("請求先");
        builder.Property(r => r.ReceiptDate).HasComment("入金日");
        builder.Property(r => r.Method).HasComment("回収方法（1=振込、2=現金、3=受取手形、4=電子記録債権）");
        builder.Property(r => r.Amount).HasPrecision(18, 0).HasComment("受取金額（取消はマイナス）");
        builder.Property(r => r.Fee).HasPrecision(18, 0).HasComment("差し引かれた振込手数料");
        builder.Property(r => r.Note).HasMaxLength(200);
        builder.Property(r => r.ReversalOfId).HasComment("取消の場合の元の入金");
        builder.Property(r => r.IsReversed).HasComment("取り消された");
        builder.Property(r => r.InvoiceId).HasComment("この入金を載せた請求書");
        builder.Property(r => r.JournalEntryId).HasComment("入金の仕訳");
        builder.Ignore(r => r.Total);

        builder.HasOne<Customer>().WithMany().HasForeignKey(r => r.CustomerId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Receipt>().WithOne().HasForeignKey<Receipt>(r => r.ReversalOfId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne(r => r.Invoice).WithMany().HasForeignKey(r => r.InvoiceId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne(r => r.JournalEntry).WithOne().HasForeignKey<Receipt>(r => r.JournalEntryId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class InvoiceConfiguration : IEntityTypeConfiguration<Invoice>
{
    public void Configure(EntityTypeBuilder<Invoice> builder)
    {
        builder.ToTable("Invoices", t => t.HasComment("請求書"));
        builder.ConfigureAudit();

        builder.HasIndex(i => i.InvoiceNumber).IsUnique();
        // 同じ請求先を同じ締日で二重に締めない（都度締めと取り消した請求書は除く）。
        builder.HasIndex(i => new { i.CustomerId, i.ClosingDate }).IsUnique()
            .HasFilter("[Status] = 1 AND [IsPerTransaction] = 0");
        builder.Property(i => i.InvoiceNumber).HasMaxLength(10).IsRequired().HasComment("請求番号");
        builder.Property(i => i.CustomerId).HasComment("請求先");
        builder.Property(i => i.ClosingDate).HasComment("締日");
        builder.Property(i => i.PeriodFrom).HasComment("締め期間の開始日（null=初回）");
        builder.Property(i => i.DueDate).HasComment("入金予定日");
        builder.Property(i => i.IsPerTransaction).HasComment("都度締め");
        builder.Property(i => i.Status).HasComment("状態（1=発行、9=締め取消）");
        builder.Property(i => i.PreviousAmount).HasPrecision(18, 0).HasComment("前回請求額");
        builder.Property(i => i.ReceiptAmount).HasPrecision(18, 0).HasComment("入金額");
        builder.Property(i => i.SalesAmount).HasPrecision(18, 0).HasComment("今回売上額（税抜）");
        builder.Property(i => i.TaxAmount).HasPrecision(18, 0).HasComment("今回の消費税");
        builder.Property(i => i.TaxAdjustment).HasPrecision(18, 0).HasComment("消費税の調整額");
        builder.Property(i => i.TaxBasis).HasComment("消費税の根拠（1=請求単位、2=伝票単位、3=その他）");
        builder.Property(i => i.JournalEntryId).HasComment("消費税の調整仕訳");
        builder.Property(i => i.CancelJournalEntryId).HasComment("締め取消の赤仕訳");
        builder.Ignore(i => i.CarriedOver);
        builder.Ignore(i => i.BilledAmount);

        builder.HasOne<Customer>().WithMany().HasForeignKey(i => i.CustomerId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne(i => i.JournalEntry).WithOne().HasForeignKey<Invoice>(i => i.JournalEntryId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne(i => i.CancelJournalEntry).WithOne().HasForeignKey<Invoice>(i => i.CancelJournalEntryId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasMany(i => i.Taxes).WithOne().HasForeignKey(t => t.InvoiceId).OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class InvoiceTaxConfiguration : IEntityTypeConfiguration<InvoiceTax>
{
    public void Configure(EntityTypeBuilder<InvoiceTax> builder)
    {
        builder.ToTable("InvoiceTaxes", t => t.HasComment("請求書の税率ごとの消費税"));
        builder.HasIndex(t => new { t.InvoiceId, t.TaxCategory, t.TaxRate }).IsUnique();
        builder.Property(t => t.TaxRate).HasPrecision(5, 4).HasComment("税率（0.1=10%）");
        builder.Property(t => t.AmountExcludingTax).HasPrecision(18, 0);
        builder.Property(t => t.TaxAmount).HasPrecision(18, 0);
    }
}
