using BusinessCore.Domain.Masters;
using BusinessCore.Domain.Sales;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BusinessCore.Infrastructure.Persistence.Configurations;

/// <summary>受注のテーブル定義。</summary>
internal sealed class SalesOrderConfiguration : IEntityTypeConfiguration<SalesOrder>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<SalesOrder> builder)
    {
        builder.ToTable("SalesOrders", t => t.HasComment("受注"));
        builder.ConfigureAudit();

        builder.HasIndex(o => o.OrderNumber).IsUnique();
        builder.HasIndex(o => o.OrderDate);
        builder.Property(o => o.OrderNumber).HasMaxLength(10).IsRequired().HasComment("受注番号");
        builder.Property(o => o.Note).HasMaxLength(200);
        builder.Property(o => o.StaffEmployeeId).HasComment("担当者");
        builder.Property(o => o.DepartmentId).HasComment("受注した時点の担当者の部署");
        builder.Property(o => o.WarehouseId).HasComment("出荷元の倉庫（任意。出荷の画面の初期値。null は会社マスタの既定の倉庫）");
        builder.HasOne<Warehouse>().WithMany().HasForeignKey(o => o.WarehouseId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Employee>().WithMany().HasForeignKey(o => o.StaffEmployeeId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Department>().WithMany().HasForeignKey(o => o.DepartmentId).OnDelete(DeleteBehavior.Restrict);
        builder.Property(o => o.DeliveryName).HasMaxLength(100).HasComment("納入先名（null=得意先に納入）");
        builder.Property(o => o.DeliveryPostalCode).HasMaxLength(8);
        builder.Property(o => o.DeliveryAddress).HasMaxLength(200);
        builder.Property(o => o.DeliveryPhone).HasMaxLength(20);
        builder.HasOne<DeliveryDestination>().WithMany().HasForeignKey(o => o.DeliveryDestinationId).OnDelete(DeleteBehavior.Restrict);
        builder.Property(o => o.TaxUnit).HasComment("受注時点の消費税の計算単位（1=請求、2=伝票、3=明細）");
        builder.Property(o => o.IsExportTrade).HasComment("輸出免税の取引か（受注時点。出荷の伝票に写す）");
        builder.Property(o => o.TaxRounding).HasComment("受注時点の消費税の端数処理（1=切捨、2=四捨五入、3=切上）");
        builder.Property(o => o.AmountRounding).HasComment("受注時点の金額の端数処理（1=切捨、2=四捨五入、3=切上）");
        builder.Ignore(o => o.Settings);
        builder.Property(o => o.Status).HasComment("状態（1=受注、2=一部出荷、3=出荷済、9=取消）");
        builder.Ignore(o => o.AmountExcludingTax);
        builder.Ignore(o => o.CanModify);

        builder.HasOne<Customer>().WithMany().HasForeignKey(o => o.CustomerId).OnDelete(DeleteBehavior.Restrict);
        builder.HasMany(o => o.Lines).WithOne().HasForeignKey(l => l.SalesOrderId).OnDelete(DeleteBehavior.Cascade);
        builder.HasMany(o => o.TaxAdjustments).WithOne().HasForeignKey(a => a.SalesOrderId).OnDelete(DeleteBehavior.Cascade);
    }
}

/// <summary>受注の消費税の手入力のテーブル定義。</summary>
internal sealed class SalesOrderTaxAdjustmentConfiguration : IEntityTypeConfiguration<SalesOrderTaxAdjustment>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<SalesOrderTaxAdjustment> builder)
    {
        builder.ToTable("SalesOrderTaxAdjustments", t => t.HasComment("受注の消費税の手入力"));
        builder.HasIndex(a => new { a.SalesOrderId, a.TaxCategory }).IsUnique();
        builder.Property(a => a.TaxAmount).HasPrecision(18, 0);
    }
}

/// <summary>受注明細のテーブル定義。</summary>
internal sealed class SalesOrderLineConfiguration : IEntityTypeConfiguration<SalesOrderLine>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<SalesOrderLine> builder)
    {
        builder.ToTable("SalesOrderLines", t =>
        {
            t.HasComment("受注明細");
            t.HasCheckConstraint("CK_SalesOrderLines_Quantity", "[Quantity] > 0");
            t.HasCheckConstraint("CK_SalesOrderLines_Conversion", "[ConversionQuantity] > 0");
            t.HasCheckConstraint("CK_SalesOrderLines_Shipped", "[ShippedQuantity] BETWEEN 0 AND [Quantity] * [ConversionQuantity]");
        });

        builder.HasIndex(l => new { l.SalesOrderId, l.LineNo }).IsUnique();
        builder.Property(l => l.ProductName).HasMaxLength(100).IsRequired().HasComment("受注時点の商品名");
        builder.Property(l => l.Unit).HasMaxLength(10).IsRequired().HasComment("受注した単位（数量と単価はこの単位）");
        builder.Property(l => l.BaseUnit).HasMaxLength(10).IsRequired().HasComment("基準単位の名称");
        builder.Property(l => l.ConversionQuantity).HasPrecision(18, ProductUnit.ConversionDecimalPlaces).HasDefaultValue(1m)
            .HasComment("換算数量（受注した単位1つが基準単位いくつか）");
        builder.Property(l => l.UnitPrice).HasPrecision(18, 3).HasComment("受注時点の単価（税抜。単価が税込の行は税込）");
        builder.Property(l => l.IsTaxInclusive).HasComment("単価が税込（内税）か");
        builder.Property(l => l.TaxCategory).HasComment("受注時点の税区分（1=標準、2=軽減、3=輸出免税、4=不課税、9=非課税）");
        builder.Property(l => l.Amount).HasPrecision(18, 0).HasComment("金額（円。数量×単価。単価が税込の行は税込）");
        builder.Property(l => l.NetAmount).HasPrecision(18, 0).HasComment("税抜金額（円。単価が税抜の行は金額と同じ）");
        builder.Ignore(l => l.RemainingQuantity);
        builder.Ignore(l => l.BaseQuantity);
        builder.Property(l => l.ShippedQuantity).HasPrecision(18, 5).HasComment("出荷済みの数量（基準単位）");
        builder.Property(l => l.CategoryName).HasMaxLength(LineCategory.NameMaxLength).IsRequired().HasDefaultValue("受注")
            .HasComment("区分名（受注時点）");
        builder.Property(l => l.Behavior).HasDefaultValue(LineBehavior.Normal).ValueGeneratedNever()
            .HasComment("区分の扱い（1=通常、2=値引き、3=サンプル、4=送料・手数料、5=諸口）");
        builder.Property(l => l.LostQuantity).HasPrecision(18, 5).HasComment("失注にした数量（基準単位）");
        builder.Property(l => l.IsAmountOverridden).HasComment("金額を直接変えた");

        builder.HasOne<Product>().WithMany().HasForeignKey(l => l.ProductId).OnDelete(DeleteBehavior.Restrict);
    }
}
