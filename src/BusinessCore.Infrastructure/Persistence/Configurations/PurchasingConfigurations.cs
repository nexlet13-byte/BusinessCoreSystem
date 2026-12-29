using BusinessCore.Domain.Masters;
using BusinessCore.Domain.Purchasing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BusinessCore.Infrastructure.Persistence.Configurations;

/// <summary>発注のテーブル定義。</summary>
internal sealed class PurchaseOrderConfiguration : IEntityTypeConfiguration<PurchaseOrder>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<PurchaseOrder> builder)
    {
        builder.ToTable("PurchaseOrders", t => t.HasComment("発注（仕入先への注文。入荷するまで、仕訳も在庫も動かない）"));
        builder.ConfigureAudit();

        builder.HasIndex(o => o.OrderNumber).IsUnique();
        builder.HasIndex(o => new { o.SupplierId, o.OrderDate });
        builder.HasIndex(o => o.OrderDate);
        builder.Property(o => o.OrderNumber).HasMaxLength(10).IsRequired().HasComment("発注番号");
        builder.Property(o => o.SupplierId).HasComment("仕入先");
        builder.Property(o => o.WarehouseId).HasComment("入荷先の倉庫");
        builder.Property(o => o.OrderDate).HasComment("発注日");
        builder.Property(o => o.ExpectedDate).HasComment("納期（入荷の予定日）");
        builder.Property(o => o.Note).HasMaxLength(PurchaseOrder.NoteMaxLength).HasComment("備考");
        builder.Property(o => o.TaxRounding).HasComment("発注時点の消費税の端数処理（1=切捨、2=四捨五入、3=切上）");
        builder.Property(o => o.AmountRounding).HasComment("発注時点の金額の端数処理（1=切捨、2=四捨五入、3=切上）");
        builder.Property(o => o.Status).HasComment("状態（1=発注済、2=一部入荷、3=入荷完了、4=打ち切り、9=取消）");
        builder.Ignore(o => o.Settings);
        builder.Ignore(o => o.AmountExcludingTax);
        builder.Ignore(o => o.CanModify);
        builder.Ignore(o => o.CanReceive);

        builder.HasOne<Supplier>().WithMany().HasForeignKey(o => o.SupplierId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Warehouse>().WithMany().HasForeignKey(o => o.WarehouseId).OnDelete(DeleteBehavior.Restrict);
        builder.HasMany(o => o.Lines).WithOne().HasForeignKey(l => l.PurchaseOrderId).OnDelete(DeleteBehavior.Cascade);
    }
}

/// <summary>発注明細のテーブル定義。</summary>
internal sealed class PurchaseOrderLineConfiguration : IEntityTypeConfiguration<PurchaseOrderLine>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<PurchaseOrderLine> builder)
    {
        builder.ToTable("PurchaseOrderLines", t =>
        {
            t.HasComment("発注明細");
            t.HasCheckConstraint("CK_PurchaseOrderLines_Quantity", "[Quantity] > 0");
            t.HasCheckConstraint("CK_PurchaseOrderLines_Conversion", "[ConversionQuantity] > 0");
            t.HasCheckConstraint("CK_PurchaseOrderLines_Received", "[ReceivedQuantity] >= 0");
        });

        builder.HasIndex(l => new { l.PurchaseOrderId, l.LineNo }).IsUnique();
        builder.HasIndex(l => l.ProductId);
        builder.Property(l => l.ProductId).HasComment("商品");
        builder.Property(l => l.ProductName).HasMaxLength(100).IsRequired().HasComment("発注時点の商品名");
        builder.Property(l => l.Unit).HasMaxLength(10).IsRequired().HasComment("発注した単位（数量と単価はこの単位）");
        builder.Property(l => l.BaseUnit).HasMaxLength(10).IsRequired().HasComment("基準単位の名称");
        builder.Property(l => l.ConversionQuantity).HasPrecision(18, ProductUnit.ConversionDecimalPlaces).HasDefaultValue(1m)
            .HasComment("換算数量（発注した単位1つが基準単位いくつか）");
        builder.Property(l => l.Quantity).HasPrecision(18, 2).HasComment("数量（発注した単位）");
        builder.Property(l => l.UnitPrice).HasPrecision(18, ProductUnit.PurchasePriceDecimalPlaces).HasComment("単価（税抜。発注した単位あたり）");
        builder.Property(l => l.TaxCategory).HasComment("発注時点の税区分（1=標準、2=軽減、4=不課税、9=非課税）");
        builder.Property(l => l.Amount).HasPrecision(18, 0).HasComment("金額（円。税抜。数量×単価）");
        builder.Property(l => l.ReceivedQuantity).HasPrecision(18, 5).HasComment("入荷した数量（基準単位。合格した数量。入荷の取消で減る）");
        builder.Ignore(l => l.BaseQuantity);
        builder.Ignore(l => l.RemainingQuantity);

        builder.HasOne<Product>().WithMany().HasForeignKey(l => l.ProductId).OnDelete(DeleteBehavior.Restrict);
    }
}

/// <summary>入荷のテーブル定義。</summary>
internal sealed class ReceivingConfiguration : IEntityTypeConfiguration<Receiving>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<Receiving> builder)
    {
        builder.ToTable("Receivings", t => t.HasComment("入荷（検品して在庫に入れる。金額は暫定の単価。仕入先の請求書で確定するまでは未仕入）"));
        builder.ConfigureAudit();

        builder.HasIndex(r => r.ReceivingNumber).IsUnique();
        builder.HasIndex(r => new { r.SupplierId, r.ReceivingDate });
        builder.HasIndex(r => r.ReceivingDate);
        builder.Property(r => r.ReceivingNumber).HasMaxLength(10).IsRequired().HasComment("入荷番号");
        builder.Property(r => r.SupplierId).HasComment("仕入先");
        builder.Property(r => r.WarehouseId).HasComment("入荷先の倉庫");
        builder.Property(r => r.ReceivingDate).HasComment("入荷日（在庫と仕訳の日付）");
        builder.Property(r => r.Note).HasMaxLength(Receiving.NoteMaxLength).HasComment("備考");
        builder.Property(r => r.TaxRounding).HasComment("入荷時点の消費税の端数処理（1=切捨、2=四捨五入、3=切上）");
        builder.Property(r => r.AmountRounding).HasComment("入荷時点の金額の端数処理（1=切捨、2=四捨五入、3=切上）");
        builder.Property(r => r.Status).HasComment("状態（1=入荷済、9=取消）");
        builder.Property(r => r.JournalEntryId).HasComment("入荷の仕訳");
        builder.Property(r => r.CancelJournalEntryId).HasComment("取消の仕訳");
        builder.Ignore(r => r.Settings);
        builder.Ignore(r => r.AmountExcludingTax);

        builder.HasOne<Supplier>().WithMany().HasForeignKey(r => r.SupplierId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Warehouse>().WithMany().HasForeignKey(r => r.WarehouseId).OnDelete(DeleteBehavior.Restrict);
        builder.HasMany(r => r.Lines).WithOne().HasForeignKey(l => l.ReceivingId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne(r => r.JournalEntry).WithOne().HasForeignKey<Receiving>(r => r.JournalEntryId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne(r => r.CancelJournalEntry).WithOne().HasForeignKey<Receiving>(r => r.CancelJournalEntryId).OnDelete(DeleteBehavior.Restrict);
    }
}

/// <summary>入荷明細のテーブル定義。</summary>
internal sealed class ReceivingLineConfiguration : IEntityTypeConfiguration<ReceivingLine>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<ReceivingLine> builder)
    {
        builder.ToTable("ReceivingLines", t =>
        {
            t.HasComment("入荷明細");
            t.HasCheckConstraint("CK_ReceivingLines_Quantity", "[Quantity] > 0 AND [RejectedQuantity] >= 0 AND [RejectedQuantity] <= [Quantity]");
            t.HasCheckConstraint("CK_ReceivingLines_Conversion", "[ConversionQuantity] > 0");
        });

        builder.HasIndex(l => new { l.ReceivingId, l.LineNo }).IsUnique();
        builder.HasIndex(l => l.ProductId);
        builder.HasIndex(l => l.PurchaseOrderLineId);
        builder.Property(l => l.LineNo).HasComment("行番号");
        builder.Property(l => l.PurchaseOrderLineId).HasComment("元の発注明細（発注のない入荷は空）");
        builder.Property(l => l.ProductId).HasComment("商品");
        builder.Property(l => l.ProductName).HasMaxLength(100).IsRequired().HasComment("入荷時点の商品名");
        builder.Property(l => l.Unit).HasMaxLength(10).IsRequired().HasComment("入荷した単位（数量と単価はこの単位）");
        builder.Property(l => l.BaseUnit).HasMaxLength(10).IsRequired().HasComment("基準単位の名称");
        builder.Property(l => l.ConversionQuantity).HasPrecision(18, ProductUnit.ConversionDecimalPlaces).HasDefaultValue(1m)
            .HasComment("換算数量（入荷した単位1つが基準単位いくつか）");
        builder.Property(l => l.Quantity).HasPrecision(18, 2).HasComment("納品された数量（入荷した単位）");
        builder.Property(l => l.RejectedQuantity).HasPrecision(18, 2).HasComment("検品で不合格にした数量（入荷した単位。在庫に入らず、発注残に戻る）");
        builder.Property(l => l.UnitPrice).HasPrecision(18, ProductUnit.PurchasePriceDecimalPlaces).HasComment("暫定の単価（税抜。入荷した単位あたり）");
        builder.Property(l => l.TaxCategory).HasComment("入荷時点の税区分（1=標準、2=軽減、4=不課税、9=非課税）");
        builder.Property(l => l.Amount).HasPrecision(18, 0).HasComment("金額（円。税抜。合格した数量×単価。在庫に入る評価額と同じ）");
        builder.Ignore(l => l.AcceptedQuantity);
        builder.Ignore(l => l.BaseAcceptedQuantity);

        builder.HasOne<Product>().WithMany().HasForeignKey(l => l.ProductId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<PurchaseOrderLine>().WithMany().HasForeignKey(l => l.PurchaseOrderLineId).OnDelete(DeleteBehavior.Restrict);
    }
}

