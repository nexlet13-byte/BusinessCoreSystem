using BusinessCore.Domain.Accounting;
using BusinessCore.Domain.Masters;
using BusinessCore.Domain.Sales;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BusinessCore.Infrastructure.Persistence.Configurations;

/// <summary>出荷・売上伝票のテーブル定義。</summary>
internal sealed class SalesSlipConfiguration : IEntityTypeConfiguration<SalesSlip>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<SalesSlip> builder)
    {
        builder.ToTable("SalesSlips", t => t.HasComment("出荷・売上伝票"));
        builder.ConfigureAudit();

        builder.HasIndex(s => s.SlipNumber).IsUnique();
        builder.HasIndex(s => s.SalesDate);
        builder.HasIndex(s => s.ShipmentDate);
        builder.Property(s => s.SlipNumber).HasMaxLength(10).IsRequired().HasComment("伝票番号");
        builder.Property(s => s.CustomerId).HasComment("得意先");
        builder.Property(s => s.BillingCustomerId).HasComment("請求先（出荷時点）");
        builder.Property(s => s.ShipmentDate).HasComment("出荷日（赤伝は赤伝の日付）");
        builder.Property(s => s.SalesDate).HasComment("売上計上日（null=未計上）");
        builder.Property(s => s.IssueDate).HasComment("起票日");
        builder.Property(s => s.DeliveryDate).HasComment("納品日");
        builder.Property(s => s.IsCashSale).HasComment("現金売り（現金の得意先の売上。請求日を付けず、売上と同時に現金の入金を登録する）");
        builder.Property(s => s.BillingDate).HasComment("請求日（締めの対象を決める。現金売りは null）");
        builder.HasIndex(s => s.BillingDate);
        builder.Ignore(s => s.PlannedSalesDate);
        builder.Property(s => s.RecognitionBasis).HasComment("計上基準（1=出荷日、2=検収、3=売上日（起票日）、4=納品日）");
        builder.Property(s => s.Status).HasComment("状態（1=未検収、2=売上計上、3=赤伝取消、9=出荷取消）");
        builder.Property(s => s.ReversalOfId).HasComment("赤伝の場合の元の伝票");
        builder.Property(s => s.TaxUnit).HasComment("消費税の計算単位（受注時点）");
        builder.Property(s => s.IsExportTrade).HasComment("輸出免税の取引か（登録時点。出荷は受注の値）");
        builder.Property(s => s.TaxRounding).HasComment("消費税の端数処理（受注時点）");
        builder.Property(s => s.AmountRounding).HasComment("金額の端数処理（受注時点）");
        builder.Property(s => s.AmountExcludingTax).HasPrecision(18, 0).HasComment("税抜金額（円）");
        builder.Property(s => s.TaxAmount).HasPrecision(18, 0).HasComment("消費税（円）");
        builder.Property(s => s.JournalEntryId).HasComment("売上の仕訳");
        builder.Property(s => s.WarehouseId).HasComment("出荷元の倉庫（在庫管理品を出荷した伝票だけ。赤伝・訂正後の伝票は元と同じ）");
        builder.Property(s => s.CostJournalEntryId).HasComment("売上原価の仕訳（売上の仕訳とは別。原価が0の伝票は null）");
        builder.Ignore(s => s.StockCostAmount);
        builder.Ignore(s => s.SampleCostAmount);
        builder.HasOne<Warehouse>().WithMany().HasForeignKey(s => s.WarehouseId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne(s => s.CostJournalEntry).WithOne().HasForeignKey<SalesSlip>(s => s.CostJournalEntryId).OnDelete(DeleteBehavior.Restrict);
        builder.Property(s => s.DeliveryName).HasMaxLength(100);
        builder.Property(s => s.DeliveryPostalCode).HasMaxLength(8);
        builder.Property(s => s.DeliveryAddress).HasMaxLength(200);
        builder.Property(s => s.DeliveryPhone).HasMaxLength(20);
        builder.Property(s => s.Note).HasMaxLength(200);
        builder.Ignore(s => s.Settings);
        builder.Ignore(s => s.IsReversal);
        builder.Ignore(s => s.CanCorrect);
        builder.Property(s => s.CorrectionOfId).HasComment("訂正後の伝票の場合の元の伝票");
        builder.HasOne<SalesSlip>().WithMany().HasForeignKey(s => s.CorrectionOfId).OnDelete(DeleteBehavior.Restrict);
        builder.Ignore(s => s.AmountIncludingTax);

        builder.HasOne<SalesOrder>().WithMany().HasForeignKey(s => s.SalesOrderId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Customer>().WithMany().HasForeignKey(s => s.CustomerId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Customer>().WithMany().HasForeignKey(s => s.BillingCustomerId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Employee>().WithMany().HasForeignKey(s => s.StaffEmployeeId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Department>().WithMany().HasForeignKey(s => s.DepartmentId).OnDelete(DeleteBehavior.Restrict);
        // 1枚の伝票を打ち消せる赤伝は1枚だけ。
        builder.HasOne<SalesSlip>().WithOne().HasForeignKey<SalesSlip>(s => s.ReversalOfId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne(s => s.JournalEntry).WithOne().HasForeignKey<SalesSlip>(s => s.JournalEntryId).OnDelete(DeleteBehavior.Restrict);
        builder.Property(s => s.InvoiceId).HasComment("請求した請求書（null=未請求）");
        builder.Property(s => s.PrintSnapshot).HasComment("出荷した時点の、納品書に印字するマスタの内容（JSON）");
        builder.HasOne(s => s.Invoice).WithMany().HasForeignKey(s => s.InvoiceId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(s => new { s.BillingCustomerId, s.InvoiceId });

        // 得意先（請求先）ごとの、期間内の伝票を探す問い合わせ用（得意先元帳・売上明細一覧・売上集計の担当や範囲の絞り込み）。
        builder.HasIndex(s => new { s.CustomerId, s.SalesDate });
        builder.HasIndex(s => new { s.BillingCustomerId, s.SalesDate });
        builder.HasMany(s => s.Lines).WithOne().HasForeignKey(l => l.SalesSlipId).OnDelete(DeleteBehavior.Cascade);
        builder.HasMany(s => s.Taxes).WithOne().HasForeignKey(t => t.SalesSlipId).OnDelete(DeleteBehavior.Cascade);
    }
}

/// <summary>出荷・売上明細のテーブル定義。</summary>
internal sealed class SalesSlipLineConfiguration : IEntityTypeConfiguration<SalesSlipLine>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<SalesSlipLine> builder)
    {
        builder.ToTable("SalesSlipLines", t => t.HasComment("出荷・売上明細"));
        builder.HasIndex(l => new { l.SalesSlipId, l.LineNo }).IsUnique();
        builder.Property(l => l.OrderLineNo).HasComment("出荷元の受注の行番号");
        builder.Property(l => l.IsAmountOverridden).HasComment("金額を直接変えた");
        builder.Property(l => l.CategoryName).HasMaxLength(LineCategory.NameMaxLength).IsRequired().HasDefaultValue("売上")
            .HasComment("区分名");
        builder.Property(l => l.Behavior).HasDefaultValue(LineBehavior.Normal).ValueGeneratedNever()
            .HasComment("区分の扱い（1=通常、2=値引き、3=サンプル、4=送料・手数料、5=諸口、6=返品、7=割戻し、8=金額調整、9=消費税調整）");
        builder.Property(l => l.ProductName).HasMaxLength(100).IsRequired();
        builder.Property(l => l.Unit).HasMaxLength(10).IsRequired();
        builder.Property(l => l.BaseUnit).HasMaxLength(10).IsRequired().HasComment("基準単位の名称");
        builder.Property(l => l.ConversionQuantity).HasPrecision(18, ProductUnit.ConversionDecimalPlaces).HasDefaultValue(1m)
            .HasComment("換算数量（伝票の単位1つが基準単位いくつか）");
        builder.Ignore(l => l.BaseQuantity);
        builder.Property(l => l.Quantity).HasPrecision(18, 5).HasComment("数量（赤伝はマイナス）");
        builder.Property(l => l.TaxDelta).HasPrecision(18, 0).HasComment("消費税調整の行で加減する消費税（円）");
        builder.Property(l => l.RelatedSlipNumber).HasMaxLength(10).HasComment("調整する元の伝票番号");
        builder.Property(l => l.UnitPrice).HasPrecision(18, 3).HasComment("単価（単価が税込の行は税込）");
        builder.Property(l => l.IsTaxInclusive).HasComment("単価が税込（内税）か");
        builder.Property(l => l.TaxCategory).HasComment("税区分（1=標準、2=軽減、3=輸出免税、4=不課税、9=非課税）");
        builder.Property(l => l.Amount).HasPrecision(18, 0).HasComment("金額（円。数量×単価。単価が税込の行は税込）");
        builder.Property(l => l.NetAmount).HasPrecision(18, 0).HasComment("税抜金額（円。単価が税抜の行は金額と同じ）");
        builder.Property(l => l.CostAmount).HasPrecision(18, 0).HasComment("原価（円。在庫管理品の行は、払い出した在庫の評価額。在庫に戻した返品の行は戻した評価額のマイナス。赤伝は符号が逆。原価のない行（廃棄した返品を含む）は null）");
        builder.Ignore(l => l.CorrectionSourceLineNo);
        builder.Property(l => l.CostKind).HasComment("原価の種類（1=在庫の払出原価、null=原価なし）");
        builder.HasOne<Product>().WithMany().HasForeignKey(l => l.ProductId).OnDelete(DeleteBehavior.Restrict);
    }
}

/// <summary>出荷・売上の税率ごとの消費税のテーブル定義。</summary>
internal sealed class SalesSlipTaxConfiguration : IEntityTypeConfiguration<SalesSlipTax>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<SalesSlipTax> builder)
    {
        builder.ToTable("SalesSlipTaxes", t => t.HasComment("出荷・売上の税率ごとの消費税"));
        builder.HasIndex(t => new { t.SalesSlipId, t.TaxCategory }).IsUnique();
        builder.Property(t => t.TaxRate).HasPrecision(5, 4).HasComment("税率（0.1=10%）");
        builder.Property(t => t.AmountExcludingTax).HasPrecision(18, 0);
        builder.Property(t => t.InclusiveAmount).HasPrecision(18, 0).HasComment("内税（税込単価）の明細の金額の合計（税込）");
        builder.Property(t => t.IncludedTaxAmount).HasPrecision(18, 0).HasComment("内税の明細に含まれる消費税");
        builder.Ignore(t => t.ExclusiveAmount);
        builder.Property(t => t.TaxAmount).HasPrecision(18, 0);
        builder.Property(t => t.IsAdjusted).HasComment("消費税を手入力した");
        builder.Property(t => t.AdjustmentAmount).HasPrecision(18, 0).HasComment("消費税のうち、消費税調整の行の額");
    }
}

/// <summary>仕訳のテーブル定義。</summary>
internal sealed class JournalEntryConfiguration : IEntityTypeConfiguration<JournalEntry>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<JournalEntry> builder)
    {
        builder.ToTable("JournalEntries", t => t.HasComment("仕訳"));
        builder.ConfigureAudit();
        builder.HasIndex(j => j.EntryNumber).IsUnique();
        builder.HasIndex(j => j.EntryDate);
        builder.Property(j => j.SourceType).HasComment("仕訳の種別（1=売上、2=入金、3=締めの調整、4=開始残高、5=引当金の開始残高、6=引当金の繰入・戻入、7=開始在庫、8=入荷、9=売上原価、10=給与）");
        builder.Property(j => j.EntryNumber).HasMaxLength(10).IsRequired().HasComment("仕訳番号");
        builder.Property(j => j.EntryDate).HasComment("仕訳の日付");
        builder.Property(j => j.Description).HasMaxLength(200).IsRequired().HasComment("摘要");
        builder.Ignore(j => j.TotalDebit);
        builder.Ignore(j => j.TotalCredit);
        builder.HasMany(j => j.Lines).WithOne().HasForeignKey(l => l.JournalEntryId).OnDelete(DeleteBehavior.Cascade);
    }
}

/// <summary>仕訳明細のテーブル定義。</summary>
internal sealed class JournalLineConfiguration : IEntityTypeConfiguration<JournalLine>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<JournalLine> builder)
    {
        builder.ToTable("JournalLines", t =>
        {
            t.HasComment("仕訳明細");
            t.HasCheckConstraint("CK_JournalLines_OneSide", "[Debit] = 0 OR [Credit] = 0");
            // 補助なしは NULL。月次残高は補助なしを 0 で持つので、0 が入ると補助なしの行と混ざる。
            t.HasCheckConstraint("CK_JournalLines_CustomerId", "[CustomerId] IS NULL OR [CustomerId] > 0");
            t.HasCheckConstraint("CK_JournalLines_SupplierId", "[SupplierId] IS NULL OR [SupplierId] > 0");
            // 補助は、得意先か仕入先のどちらか1つだけ。月次残高のキーが一意に決まる。
            t.HasCheckConstraint("CK_JournalLines_OneSubledger", "[CustomerId] IS NULL OR [SupplierId] IS NULL");
        });
        builder.HasIndex(l => new { l.JournalEntryId, l.LineNo }).IsUnique();
        builder.Property(l => l.Debit).HasPrecision(18, 0).HasComment("借方金額（赤仕訳はマイナス）");
        builder.Property(l => l.Credit).HasPrecision(18, 0).HasComment("貸方金額（赤仕訳はマイナス）");
        builder.Property(l => l.CustomerId).HasComment("補助（得意先）");
        builder.Property(l => l.SupplierId).HasComment("補助（仕入先）");
        builder.HasOne<Account>().WithMany().HasForeignKey(l => l.AccountId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Customer>().WithMany().HasForeignKey(l => l.CustomerId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Supplier>().WithMany().HasForeignKey(l => l.SupplierId).OnDelete(DeleteBehavior.Restrict);
    }
}
