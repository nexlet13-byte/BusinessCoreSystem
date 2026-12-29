using BusinessCore.Domain.Accounting;
using BusinessCore.Domain.Inventory;
using BusinessCore.Domain.Masters;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BusinessCore.Infrastructure.Persistence.Configurations;

/// <summary>開始在庫のテーブル定義。</summary>
internal sealed class InventoryOpeningConfiguration : IEntityTypeConfiguration<InventoryOpening>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<InventoryOpening> builder)
    {
        builder.ToTable("InventoryOpenings", t => t.HasComment("開始在庫（前のシステムから引き継ぐ在庫。倉庫と基準日を決めて、複数の商品をまとめて登録する）"));
        builder.ConfigureAudit();

        builder.HasIndex(o => o.OpeningNumber).IsUnique();
        builder.HasIndex(o => new { o.WarehouseId, o.OpeningDate });
        builder.Property(o => o.OpeningNumber).HasMaxLength(10).IsRequired().HasComment("開始在庫番号");
        builder.Property(o => o.WarehouseId).HasComment("倉庫");
        builder.Property(o => o.OpeningDate).HasComment("基準日（在庫を引き継ぐ日。仕訳の日付）");
        builder.Property(o => o.Note).HasMaxLength(InventoryOpening.NoteMaxLength).HasComment("備考");
        builder.Property(o => o.TotalAmount).HasPrecision(18, 0).HasComment("評価額の合計");
        builder.Property(o => o.Status).HasComment("状態（1=有効、2=取消）");
        builder.Property(o => o.JournalEntryId).HasComment("登録の仕訳");
        builder.Property(o => o.CancelJournalEntryId).HasComment("取消の仕訳");
        builder.HasMany(o => o.Lines).WithOne().HasForeignKey(l => l.InventoryOpeningId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne<Warehouse>().WithMany().HasForeignKey(o => o.WarehouseId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne(o => o.JournalEntry).WithOne().HasForeignKey<InventoryOpening>(o => o.JournalEntryId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne(o => o.CancelJournalEntry).WithOne().HasForeignKey<InventoryOpening>(o => o.CancelJournalEntryId).OnDelete(DeleteBehavior.Restrict);
    }
}

/// <summary>開始在庫の明細のテーブル定義。</summary>
internal sealed class InventoryOpeningLineConfiguration : IEntityTypeConfiguration<InventoryOpeningLine>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<InventoryOpeningLine> builder)
    {
        builder.ToTable("InventoryOpeningLines", t => t.HasComment("開始在庫の明細"));
        builder.HasIndex(l => new { l.InventoryOpeningId, l.LineNo }).IsUnique();
        builder.Property(l => l.LineNo).HasComment("行番号");
        builder.Property(l => l.ProductId).HasComment("商品");
        builder.Property(l => l.Quantity).HasPrecision(18, 5).HasComment("数量（基準単位）");
        builder.Property(l => l.Amount).HasPrecision(18, 0).HasComment("評価額（円）");
        builder.HasOne<Product>().WithMany().HasForeignKey(l => l.ProductId).OnDelete(DeleteBehavior.Restrict);
    }
}

/// <summary>在庫（商品 × 倉庫 × ロットの数量と評価額）のテーブル定義。</summary>
internal sealed class InventoryBalanceConfiguration : IEntityTypeConfiguration<InventoryBalance>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<InventoryBalance> builder)
    {
        builder.ToTable("InventoryBalances", t =>
        {
            t.HasComment("在庫の現在値（商品 × 倉庫 × ロット）。受払の加算で保つ集計で、更新は台帳（InventoryLedger）の SQL だけが行う。ロットなしは LotId = 0");
            t.HasCheckConstraint("CK_InventoryBalances_NonNegative", "[Quantity] >= 0 AND [Amount] >= 0");
            t.HasCheckConstraint("CK_InventoryBalances_EmptyHasNoValue", "[Quantity] > 0 OR [Amount] = 0");
        });
        builder.HasIndex(b => new { b.ProductId, b.WarehouseId, b.LotId }).IsUnique();
        builder.HasIndex(b => b.WarehouseId);
        builder.Property(b => b.ProductId).HasComment("商品");
        builder.Property(b => b.WarehouseId).HasComment("倉庫");
        builder.Property(b => b.LotId).HasComment("ロット（ロットなしは 0）");
        builder.Property(b => b.Quantity).HasPrecision(18, 5).HasComment("数量（基準単位）");
        builder.Property(b => b.Amount).HasPrecision(18, 0).HasComment("評価額（円）");
        builder.HasOne<Product>().WithMany().HasForeignKey(b => b.ProductId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Warehouse>().WithMany().HasForeignKey(b => b.WarehouseId).OnDelete(DeleteBehavior.Restrict);
    }
}

/// <summary>在庫の受払のテーブル定義。</summary>
internal sealed class InventoryMovementConfiguration : IEntityTypeConfiguration<InventoryMovement>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<InventoryMovement> builder)
    {
        builder.ToTable("InventoryMovements", t => t.HasComment("在庫の受払（在庫の変動の記録。Id は登録の順。在庫は、これの合計と一致する）"));
        builder.ConfigureAudit();

        // 受払簿（商品ごとに、日付と登録の順で読む）用。並べ替えと残の積み上げに要る列を含めて、表を読みに行かずに済ませる（測定は設計書 08）。
        builder.HasIndex(m => new { m.ProductId, m.MovementDate, m.Id }).IncludeProperties(m => new { m.WarehouseId, m.Quantity, m.Amount });
        builder.HasIndex(m => m.DocumentNumber);
        builder.Property(m => m.MovementDate).HasComment("受払の日付");
        builder.Property(m => m.ProductId).HasComment("商品");
        builder.Property(m => m.WarehouseId).HasComment("倉庫");
        builder.Property(m => m.LotId).HasComment("ロット（ロットなしは 0）");
        builder.Property(m => m.Kind).HasComment("種類（1=開始在庫、2=開始在庫の取消、3=入荷、4=入荷の取消、5=出荷、6=出荷の戻し）");
        builder.Property(m => m.Quantity).HasPrecision(18, 5).HasComment("数量（基準単位。入庫はプラス、払出はマイナス）");
        builder.Property(m => m.Amount).HasPrecision(18, 0).HasComment("評価額（円。入庫はプラス、払出はマイナス）");
        builder.Property(m => m.DocumentNumber).HasMaxLength(InventoryMovement.DocumentNumberMaxLength).IsRequired().HasComment("元になった伝票の番号");
        builder.Property(m => m.LineNo).HasComment("元になった伝票の行番号");
        builder.HasOne<Product>().WithMany().HasForeignKey(m => m.ProductId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Warehouse>().WithMany().HasForeignKey(m => m.WarehouseId).OnDelete(DeleteBehavior.Restrict);
    }
}
