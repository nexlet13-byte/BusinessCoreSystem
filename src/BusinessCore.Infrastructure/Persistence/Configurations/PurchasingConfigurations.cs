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
        builder.Property(r => r.SupplierInvoiceId).HasComment("仕入を確定した請求書（空なら未仕入。請求書の取消で空に戻る）");
        builder.HasIndex(r => r.SupplierInvoiceId);
        builder.HasOne(r => r.SupplierInvoice).WithMany().HasForeignKey(r => r.SupplierInvoiceId).OnDelete(DeleteBehavior.Restrict);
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


/// <summary>仕入返品のテーブル定義。</summary>
internal sealed class PurchaseReturnConfiguration : IEntityTypeConfiguration<PurchaseReturn>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<PurchaseReturn> builder)
    {
        builder.ToTable("PurchaseReturns", t => t.HasComment("仕入返品（仕入先へ返して在庫から出す。金額は暫定の単価。仕入先の赤伝で確定するまでは未仕入）"));
        builder.ConfigureAudit();

        builder.HasIndex(r => r.ReturnNumber).IsUnique();
        builder.HasIndex(r => new { r.SupplierId, r.ReturnDate });
        builder.HasIndex(r => r.ReturnDate);
        builder.HasIndex(r => r.SupplierInvoiceId);
        builder.Property(r => r.ReturnNumber).HasMaxLength(10).IsRequired().HasComment("返品番号");
        builder.Property(r => r.SupplierId).HasComment("仕入先");
        builder.Property(r => r.WarehouseId).HasComment("返品する商品を出す倉庫");
        builder.Property(r => r.ReturnDate).HasComment("返品日（在庫と仕訳の日付）");
        builder.Property(r => r.Note).HasMaxLength(PurchaseReturn.NoteMaxLength).HasComment("備考");
        builder.Property(r => r.TaxRounding).HasComment("返品時点の消費税の端数処理（1=切捨、2=四捨五入、3=切上）");
        builder.Property(r => r.AmountRounding).HasComment("返品時点の金額の端数処理（1=切捨、2=四捨五入、3=切上）");
        builder.Property(r => r.Status).HasComment("状態（1=返品済、9=取消）");
        builder.Property(r => r.SupplierInvoiceId).HasComment("仕入を確定した請求書（空なら未仕入。請求書の取消で空に戻る）");
        builder.Property(r => r.JournalEntryId).HasComment("返品の仕訳");
        builder.Property(r => r.CancelJournalEntryId).HasComment("取消の仕訳");
        builder.Ignore(r => r.Settings);
        builder.Ignore(r => r.AmountExcludingTax);
        builder.Ignore(r => r.IssuedAmount);

        builder.HasOne<Supplier>().WithMany().HasForeignKey(r => r.SupplierId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Warehouse>().WithMany().HasForeignKey(r => r.WarehouseId).OnDelete(DeleteBehavior.Restrict);
        builder.HasMany(r => r.Lines).WithOne().HasForeignKey(l => l.PurchaseReturnId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne(r => r.JournalEntry).WithOne().HasForeignKey<PurchaseReturn>(r => r.JournalEntryId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne(r => r.CancelJournalEntry).WithOne().HasForeignKey<PurchaseReturn>(r => r.CancelJournalEntryId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne(r => r.SupplierInvoice).WithMany().HasForeignKey(r => r.SupplierInvoiceId).OnDelete(DeleteBehavior.Restrict);
    }
}

/// <summary>仕入返品明細のテーブル定義。</summary>
internal sealed class PurchaseReturnLineConfiguration : IEntityTypeConfiguration<PurchaseReturnLine>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<PurchaseReturnLine> builder)
    {
        builder.ToTable("PurchaseReturnLines", t =>
        {
            t.HasComment("仕入返品明細");
            t.HasCheckConstraint("CK_PurchaseReturnLines_Quantity", "[Quantity] > 0");
            t.HasCheckConstraint("CK_PurchaseReturnLines_Conversion", "[ConversionQuantity] > 0");
        });

        builder.HasIndex(l => new { l.PurchaseReturnId, l.LineNo }).IsUnique();
        builder.HasIndex(l => l.ProductId);
        builder.Property(l => l.LineNo).HasComment("行番号");
        builder.Property(l => l.ProductId).HasComment("商品");
        builder.Property(l => l.ProductName).HasMaxLength(100).IsRequired().HasComment("返品時点の商品名");
        builder.Property(l => l.Unit).HasMaxLength(10).IsRequired().HasComment("返品した単位（数量と単価はこの単位）");
        builder.Property(l => l.BaseUnit).HasMaxLength(10).IsRequired().HasComment("基準単位の名称");
        builder.Property(l => l.ConversionQuantity).HasPrecision(18, ProductUnit.ConversionDecimalPlaces).HasDefaultValue(1m)
            .HasComment("換算数量（返品した単位1つが基準単位いくつか）");
        builder.Property(l => l.Quantity).HasPrecision(18, 2).HasComment("返品した数量（返品した単位）");
        builder.Property(l => l.UnitPrice).HasPrecision(18, ProductUnit.PurchasePriceDecimalPlaces).HasComment("暫定の単価（税抜。返品した単位あたり）");
        builder.Property(l => l.TaxCategory).HasComment("返品時点の税区分（1=標準、2=軽減、4=不課税、9=非課税）");
        builder.Property(l => l.Amount).HasPrecision(18, 0).HasComment("金額（円。税抜。買掛金から減らす額）");
        builder.Property(l => l.IssuedAmount).HasPrecision(18, 0).HasComment("在庫から出した評価額（円。出したときの平均単価で払い出した額）");
        builder.Ignore(l => l.BaseQuantity);

        builder.HasOne<Product>().WithMany().HasForeignKey(l => l.ProductId).OnDelete(DeleteBehavior.Restrict);
    }
}

/// <summary>仕入先の請求書（仕入）のテーブル定義。</summary>
internal sealed class SupplierInvoiceConfiguration : IEntityTypeConfiguration<SupplierInvoice>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<SupplierInvoice> builder)
    {
        builder.ToTable("SupplierInvoices", t => t.HasComment("仕入先の請求書（入荷と突き合わせて仕入を確定する。買掛金は請求額）"));
        builder.ConfigureAudit();

        builder.HasIndex(i => i.InvoiceNumber).IsUnique();
        // 同じ仕入先・請求書番号は、確定している間は二重に登録できない（取り消したあとは、同じ番号で登録し直せる）。
        builder.HasIndex(i => new { i.SupplierId, i.SupplierInvoiceNumber }).IsUnique().HasFilter("[Status] = 1");
        builder.HasIndex(i => new { i.SupplierId, i.InvoiceDate });
        builder.Property(i => i.InvoiceNumber).HasMaxLength(10).IsRequired().HasComment("社内の請求書番号");
        builder.Property(i => i.SupplierId).HasComment("仕入先");
        builder.Property(i => i.SupplierInvoiceNumber).HasMaxLength(SupplierInvoice.SupplierNumberMaxLength).IsRequired().HasComment("仕入先が付けた請求書番号");
        builder.Property(i => i.InvoiceDate).HasComment("請求日（確定の仕訳の日付）");
        builder.Property(i => i.DueDate).HasComment("支払期日");
        builder.Property(i => i.Note).HasMaxLength(SupplierInvoice.NoteMaxLength).HasComment("備考");
        builder.Property(i => i.TaxRounding).HasComment("確定時点の消費税の端数処理（1=切捨、2=四捨五入、3=切上）");
        builder.Property(i => i.AmountRounding).HasComment("確定時点の金額の端数処理（1=切捨、2=四捨五入、3=切上）");
        builder.Property(i => i.Status).HasComment("状態（1=確定、9=取消）");
        builder.Property(i => i.ProvisionalTaxAmount).HasPrecision(18, 0).HasComment("突き合わせた入荷の暫定の消費税の合計");
        builder.Property(i => i.JournalEntryId).HasComment("確定の仕訳（請求額と暫定額に差がなければ空）");
        builder.Property(i => i.CancelJournalEntryId).HasComment("取消の仕訳");
        builder.Ignore(i => i.AmountExcludingTax);
        builder.Ignore(i => i.TaxAmount);
        builder.Ignore(i => i.AmountIncludingTax);
        builder.Ignore(i => i.ProvisionalAmount);
        builder.Ignore(i => i.PriceVariance);
        builder.Ignore(i => i.TaxVariance);
        builder.Ignore(i => i.PayableAdjustment);

        builder.HasOne<Supplier>().WithMany().HasForeignKey(i => i.SupplierId).OnDelete(DeleteBehavior.Restrict);
        builder.HasMany(i => i.Lines).WithOne().HasForeignKey(l => l.SupplierInvoiceId).OnDelete(DeleteBehavior.Cascade);
        builder.HasMany(i => i.Taxes).WithOne().HasForeignKey(t => t.SupplierInvoiceId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne(i => i.JournalEntry).WithOne().HasForeignKey<SupplierInvoice>(i => i.JournalEntryId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne(i => i.CancelJournalEntry).WithOne().HasForeignKey<SupplierInvoice>(i => i.CancelJournalEntryId).OnDelete(DeleteBehavior.Restrict);
    }
}

/// <summary>仕入先の請求書の明細のテーブル定義。</summary>
internal sealed class SupplierInvoiceLineConfiguration : IEntityTypeConfiguration<SupplierInvoiceLine>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<SupplierInvoiceLine> builder)
    {
        builder.ToTable("SupplierInvoiceLines", t =>
        {
            t.HasComment("仕入先の請求書の明細（入荷・仕入返品の明細に結びつく行と、勘定科目で入れる行）");
            t.HasCheckConstraint(
                "CK_SupplierInvoiceLines_Kind",
                "([ReceivingLineId] IS NOT NULL AND [PurchaseReturnLineId] IS NULL AND [AccountId] IS NULL)"
                + " OR ([ReceivingLineId] IS NULL AND [PurchaseReturnLineId] IS NOT NULL AND [AccountId] IS NULL)"
                + " OR ([ReceivingLineId] IS NULL AND [PurchaseReturnLineId] IS NULL AND [AccountId] IS NOT NULL)");
        });

        builder.HasIndex(l => new { l.SupplierInvoiceId, l.LineNo }).IsUnique();
        builder.HasIndex(l => l.ReceivingLineId);
        builder.HasIndex(l => l.PurchaseReturnLineId);
        builder.HasIndex(l => l.ProductId);
        builder.HasIndex(l => l.AccountId);
        builder.Property(l => l.LineNo).HasComment("行番号");
        builder.Property(l => l.ReceivingLineId).HasComment("結びつけた入荷の明細（結びつかない行は空）");
        builder.Property(l => l.PurchaseReturnLineId).HasComment("結びつけた仕入返品の明細（結びつかない行は空）");
        builder.Property(l => l.ProductId).HasComment("商品（入荷・返品に結びつく行だけ）");
        builder.Property(l => l.AccountId).HasComment("勘定科目（入荷・返品に結びつかない行だけ）");
        builder.Property(l => l.Description).HasMaxLength(SupplierInvoice.DescriptionMaxLength).IsRequired().HasComment("品名（入荷に結びつく行）または摘要");
        builder.Property(l => l.Unit).HasMaxLength(10).HasComment("入荷した単位（入荷に結びつく行）");
        builder.Property(l => l.ConversionQuantity).HasPrecision(18, ProductUnit.ConversionDecimalPlaces).HasDefaultValue(1m)
            .HasComment("換算数量（1つが基準単位いくつか）");
        builder.Property(l => l.Quantity).HasPrecision(18, 2).HasComment("請求数量（入荷した単位。返品の行はマイナス。結びつかない行は0）");
        builder.Property(l => l.UnitPrice).HasPrecision(18, ProductUnit.PurchasePriceDecimalPlaces).HasComment("請求書の単価（税抜。入荷した単位あたり）");
        builder.Property(l => l.TaxCategory).HasComment("税区分（1=標準、2=軽減、4=不課税、9=非課税）");
        builder.Property(l => l.Amount).HasPrecision(18, 0).HasComment("請求書の金額（円。税抜。返品・値引きなどはマイナス）");
        builder.Property(l => l.ProvisionalAmount).HasPrecision(18, 0).HasComment("入荷・返品の暫定の金額（円。税抜。結びつく行だけ。返品の行はマイナス）");
        builder.Ignore(l => l.BaseQuantity);

        builder.HasOne<ReceivingLine>().WithMany().HasForeignKey(l => l.ReceivingLineId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<PurchaseReturnLine>().WithMany().HasForeignKey(l => l.PurchaseReturnLineId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Product>().WithMany().HasForeignKey(l => l.ProductId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Domain.Accounting.Account>().WithMany().HasForeignKey(l => l.AccountId).OnDelete(DeleteBehavior.Restrict);
    }
}

/// <summary>仕入先の請求書の税率ごとの内訳のテーブル定義。</summary>
internal sealed class SupplierInvoiceTaxConfiguration : IEntityTypeConfiguration<SupplierInvoiceTax>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<SupplierInvoiceTax> builder)
    {
        builder.ToTable("SupplierInvoiceTaxes", t => t.HasComment("仕入先の請求書の税率ごとの金額と消費税（確定した時点の値）"));

        builder.HasIndex(t => new { t.SupplierInvoiceId, t.TaxCategory }).IsUnique();
        builder.Property(t => t.TaxCategory).HasComment("税区分");
        builder.Property(t => t.TaxRate).HasPrecision(5, 4).HasComment("税率（0.10は10%）");
        builder.Property(t => t.AmountExcludingTax).HasPrecision(18, 0).HasComment("この税率の税抜金額");
        builder.Property(t => t.TaxAmount).HasPrecision(18, 0).HasComment("この税率の消費税額（請求書に書かれた額。なければ自社の計算）");
        builder.Property(t => t.CalculatedTaxAmount).HasPrecision(18, 0).HasComment("自社の計算による消費税額");
        builder.Property(t => t.IsEntered).HasComment("請求書に書かれた額を入力したか");
    }
}
