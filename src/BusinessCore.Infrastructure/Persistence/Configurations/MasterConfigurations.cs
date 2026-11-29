using BusinessCore.Domain.Accounting;
using BusinessCore.Domain.Masters;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BusinessCore.Infrastructure.Persistence.Configurations;

internal sealed class CustomerConfiguration : IEntityTypeConfiguration<Customer>
{
    public void Configure(EntityTypeBuilder<Customer> builder)
    {
        builder.ToTable("Customers", t =>
        {
            t.HasComment("得意先マスタ");
            t.HasCheckConstraint("CK_Customers_ClosingDay", "[ClosingDayValue] BETWEEN 1 AND 28 OR [ClosingDayValue] = 99");
            t.HasCheckConstraint("CK_Customers_PaymentDay", "[PaymentDayValue] BETWEEN 1 AND 28 OR [PaymentDayValue] = 99");
        });
        builder.ConfigureAudit();

        builder.HasIndex(c => c.Code).IsUnique();
        builder.Property(c => c.Code).HasMaxLength(10).IsRequired().HasComment("得意先コード");
        builder.Property(c => c.Name).HasMaxLength(100).IsRequired().HasComment("得意先名");
        builder.Property(c => c.NameKana).HasMaxLength(100);
        builder.Property(c => c.Honorific).HasMaxLength(10).IsRequired();
        builder.Property(c => c.PostalCode).HasMaxLength(8);
        builder.Property(c => c.Address).HasMaxLength(200);
        builder.Property(c => c.Phone).HasMaxLength(20);
        builder.Property(c => c.ClosingDayValue).HasComment("締日（1-28、99=末日）");
        builder.Property(c => c.PaymentMonthOffset).HasComment("入金月（0=当月、1=翌月…）");
        builder.Property(c => c.PaymentDayValue).HasComment("入金日（1-28、99=末日）");
        builder.Property(c => c.RevenueRecognitionBasis).HasComment("売上計上基準（1=出荷基準、2=検収基準）");
        builder.Ignore(c => c.ClosingDay);
    }
}

internal sealed class ProductConfiguration : IEntityTypeConfiguration<Product>
{
    public void Configure(EntityTypeBuilder<Product> builder)
    {
        builder.ToTable("Products", t => t.HasComment("商品マスタ"));
        builder.ConfigureAudit();

        builder.HasIndex(p => p.Code).IsUnique();
        builder.Property(p => p.Code).HasMaxLength(20).IsRequired().HasComment("商品コード");
        builder.Property(p => p.Name).HasMaxLength(100).IsRequired().HasComment("商品名");
        builder.Property(p => p.Unit).HasMaxLength(10).IsRequired();
        builder.Property(p => p.UnitPrice).HasComment("標準販売単価（税抜）");
        builder.Property(p => p.TaxCategory).HasComment("税区分（1=標準、2=軽減、9=非課税）");
    }
}

internal sealed class CompanyProfileConfiguration : IEntityTypeConfiguration<CompanyProfile>
{
    public void Configure(EntityTypeBuilder<CompanyProfile> builder)
    {
        builder.ToTable("CompanyProfiles", t => t.HasComment("自社情報"));
        builder.ConfigureAudit();

        builder.Property(p => p.Name).HasMaxLength(100).IsRequired();
        builder.Property(p => p.InvoiceRegistrationNumber).HasMaxLength(14).IsRequired().HasComment("適格請求書発行事業者の登録番号");
        builder.Property(p => p.PostalCode).HasMaxLength(8);
        builder.Property(p => p.Address).HasMaxLength(200);
        builder.Property(p => p.Phone).HasMaxLength(20);
        builder.Property(p => p.BankAccount).HasMaxLength(200);
        builder.Property(p => p.TaxRounding).HasComment("消費税の端数処理（1=切捨、2=四捨五入、3=切上）");
    }
}

internal sealed class AccountConfiguration : IEntityTypeConfiguration<Account>
{
    public void Configure(EntityTypeBuilder<Account> builder)
    {
        builder.ToTable("Accounts", t => t.HasComment("勘定科目マスタ"));
        builder.ConfigureAudit();

        builder.HasIndex(a => a.Code).IsUnique();
        builder.Property(a => a.Code).HasMaxLength(10).IsRequired();
        builder.Property(a => a.Name).HasMaxLength(50).IsRequired();
        builder.Property(a => a.Category).HasComment("区分（1=資産、2=負債、3=純資産、4=収益、5=費用）");
        builder.Ignore(a => a.IsDebitNormal);
    }
}
