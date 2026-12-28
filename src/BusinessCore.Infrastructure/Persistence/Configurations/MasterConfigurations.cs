using BusinessCore.Domain.Accounting;
using BusinessCore.Domain.Masters;
using BusinessCore.Domain.Tax;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BusinessCore.Infrastructure.Persistence.Configurations;

/// <summary>得意先マスタのテーブル定義。</summary>
internal sealed class CustomerConfiguration : IEntityTypeConfiguration<Customer>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<Customer> builder)
    {
        builder.ToTable("Customers", t =>
        {
            t.HasComment("得意先マスタ");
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
        builder.Property(c => c.SettlementType).HasDefaultValue(SettlementType.Credit).ValueGeneratedNever().HasComment("取引区分（1=掛け、2=現金）");
        builder.Property(c => c.ClosingType).HasComment("締め方（1=日付締め、2=都度締め）");
        builder.Property(c => c.ClosingDayValues).HasMaxLength(50).HasComment("締日の一覧（1-28、99=末日）");
        builder.Property(c => c.PaymentTerm).HasComment("入金予定の決め方（1=月と日、2=締日からの日数）");
        builder.Property(c => c.PaymentDaysAfter).HasComment("締日からの日数");
        builder.Property(c => c.PaymentMonthOffset).HasComment("入金月（0=当月、1=翌月…）");
        builder.Property(c => c.PaymentDayValue).HasComment("入金日（1-28、99=末日）");
        builder.Property(c => c.RevenueRecognitionBasis).HasComment("売上計上基準（1=出荷日、2=検収、3=売上日（起票日）、4=納品日）");
        builder.Property(c => c.SealLayout).HasComment("帳票の印影（null=会社の設定）");
        builder.Property(c => c.TaxCalculationUnit).HasComment("消費税の計算単位（null=会社の設定）");
        builder.Property(c => c.IsExportTrade).HasComment("輸出免税の取引か（受注・直接売上の初期値）");
        builder.Property(c => c.TaxRounding).HasComment("消費税の端数処理（null=会社の設定）");
        builder.Property(c => c.AmountRounding).HasComment("金額の端数処理（null=会社の設定）");
        builder.Ignore(c => c.ClosingSchedule);
        builder.Property(c => c.HolidayAdjustment).HasComment("入金日が休日の場合（1=前営業日、2=翌営業日、3=調整しない、null=会社の設定）");
        builder.Property(c => c.BillingCustomerId).HasComment("請求先（null=この得意先に請求）");
        builder.HasOne<Customer>().WithMany().HasForeignKey(c => c.BillingCustomerId).OnDelete(DeleteBehavior.Restrict);
        builder.Property(c => c.StaffEmployeeId).HasComment("営業担当者（null=担当者なし）");
        builder.HasOne<Employee>().WithMany().HasForeignKey(c => c.StaffEmployeeId).OnDelete(DeleteBehavior.Restrict);
    }
}

/// <summary>商品マスタのテーブル定義。</summary>
internal sealed class ProductConfiguration : IEntityTypeConfiguration<Product>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<Product> builder)
    {
        builder.ToTable("Products", t => t.HasComment("商品マスタ"));
        builder.ConfigureAudit();

        builder.HasIndex(p => p.Code).IsUnique();
        builder.Property(p => p.Code).HasMaxLength(20).IsRequired().HasComment("商品コード");
        builder.Property(p => p.Name).HasMaxLength(100).IsRequired().HasComment("商品名");
        builder.HasOne<UnitOfMeasure>().WithMany().HasForeignKey(p => p.UnitId).OnDelete(DeleteBehavior.Restrict);
        builder.Property(p => p.PrimaryUnitId).HasComment("主要単位（単位マスタの Id。受注・売上の入力で最初に選ばれる単位。空なら基準単位）");
        builder.Property(p => p.StockUnitId).HasComment("在庫単位（単位マスタの Id。在庫一覧・受払簿で最初に見る単位。空なら基準単位）");
        builder.Property(p => p.UnitPrice).HasPrecision(18, 3).HasComment("標準販売単価（IsPriceTaxInclusive が true なら税込）");
        builder.Property(p => p.IsPriceTaxInclusive).HasComment("単価（標準単価と販売単位ごとの単価）が税込か。標準・軽減の商品だけ true にできる");
        builder.Property(p => p.TaxCategory).HasComment("税区分（1=標準、2=軽減、4=不課税、9=非課税。輸出免税は取引で決まるので設定できない）");
        builder.Property(p => p.InventoryControl).HasDefaultValue(InventoryControl.None).ValueGeneratedNever().HasComment("在庫区分（1=管理しない、2=商品×倉庫、3=ロット）");
        builder.Property(p => p.InventoryValuation).HasDefaultValue(InventoryValuation.MovingAverage).ValueGeneratedNever().HasComment("在庫の評価方法（1=移動平均法、2=先入先出法）");
        builder.Property(p => p.CostPrice).HasPrecision(18, Product.CostPriceDecimalPlaces).HasComment("原価単価（基準単位あたり・税抜）");
        builder.Property(p => p.CostUpdateMethod).HasDefaultValue(CostUpdateMethod.Fixed).ValueGeneratedNever().HasComment("原価単価の更新方法（1=固定、2=最終仕入、3=移動平均、4=先入先出）");
    }
}

/// <summary>商品の販売単位（基準単位のほかの単位と換算数量）のテーブル定義。</summary>
internal sealed class ProductUnitConfiguration : IEntityTypeConfiguration<ProductUnit>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<ProductUnit> builder)
    {
        builder.ToTable("ProductUnits", t => t.HasComment("商品の販売単位（基準単位のほかの単位と換算数量）"));
        builder.ConfigureAudit();
        builder.HasIndex(u => new { u.ProductId, u.UnitId }).IsUnique();
        builder.Property(u => u.PurchasePrice).HasPrecision(18, 3).HasComment("この単位の仕入単価（税抜。空は原価単価×換算数量）");
        builder.Property(u => u.ConversionQuantity).HasPrecision(18, ProductUnit.ConversionDecimalPlaces).HasComment("換算数量（この単位1つが基準単位いくつか）");
        builder.Property(u => u.UnitPrice).HasPrecision(18, 3).HasComment("この単位の単価（商品の IsPriceTaxInclusive と同じ基準）。空なら基準単価×換算数量");
        builder.Property(u => u.DisplayOrder).HasComment("表示順");
        builder.HasOne(u => u.Product).WithMany().HasForeignKey(u => u.ProductId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<UnitOfMeasure>().WithMany().HasForeignKey(u => u.UnitId).OnDelete(DeleteBehavior.Restrict);
    }
}

/// <summary>自社情報のテーブル定義。</summary>
internal sealed class CompanyProfileConfiguration : IEntityTypeConfiguration<CompanyProfile>
{
    /// <inheritdoc/>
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
        builder.Property(p => p.NameKana).HasMaxLength(100);
        builder.Property(p => p.RepresentativeTitle).HasMaxLength(30);
        builder.Property(p => p.RepresentativeName).HasMaxLength(50);
        builder.Property(p => p.Address2).HasMaxLength(100);
        builder.Property(p => p.Fax).HasMaxLength(20);
        builder.Property(p => p.Email).HasMaxLength(100);
        builder.Property(p => p.FiscalClosingMonth).HasDefaultValue(3).ValueGeneratedNever().HasComment("決算月");
        builder.Property(p => p.SealLayout).HasDefaultValue(ReportSealLayout.CompanySealOnly).ValueGeneratedNever()
            .HasComment("帳票の印影（1=社印のみ、2=社印と担当者印）");
        builder.HasOne<SealImage>().WithMany().HasForeignKey(p => p.SealImageId).OnDelete(DeleteBehavior.Restrict);
        builder.Property(p => p.DefaultWarehouseId).HasComment("既定の倉庫（入荷などの倉庫の初期値。null=未設定）");
        builder.HasOne<Warehouse>().WithMany().HasForeignKey(p => p.DefaultWarehouseId).OnDelete(DeleteBehavior.Restrict);
        builder.Property(p => p.TaxRounding).HasComment("消費税の端数処理（1=切捨、2=四捨五入、3=切上）");
        builder.Property(p => p.TaxCalculationUnit).HasDefaultValue(TaxCalculationUnit.Invoice).ValueGeneratedNever()
            .HasComment("消費税の計算単位（1=請求、2=伝票、3=明細）");
        builder.Property(p => p.AmountRounding).HasDefaultValue(RoundingMode.Floor).ValueGeneratedNever().HasComment("金額の端数処理");
        builder.Property(p => p.HolidayAdjustment).HasDefaultValue(HolidayAdjustment.Next).ValueGeneratedNever()
            .HasComment("入金日が休日の場合（1=前営業日、2=翌営業日、3=調整しない）");
    }
}

/// <summary>単位マスタのテーブル定義。</summary>
internal sealed class UnitOfMeasureConfiguration : IEntityTypeConfiguration<UnitOfMeasure>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<UnitOfMeasure> builder)
    {
        builder.ToTable("Units", t => t.HasComment("単位マスタ"));
        builder.ConfigureAudit();
        builder.HasIndex(u => u.Code).IsUnique();
        builder.Property(u => u.Code).HasMaxLength(10).IsRequired();
        builder.Property(u => u.Name).HasMaxLength(UnitOfMeasure.NameMaxLength).IsRequired();
    }
}

/// <summary>電子印の画像のテーブル定義。</summary>
internal sealed class SealImageConfiguration : IEntityTypeConfiguration<SealImage>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<SealImage> builder)
    {
        builder.ToTable("SealImages", t => t.HasComment("電子印の画像"));
        builder.ConfigureAudit();
        builder.Property(i => i.ContentType).HasMaxLength(20).IsRequired();
        builder.Property(i => i.Content).IsRequired();
    }
}

/// <summary>納入先マスタのテーブル定義。</summary>
internal sealed class DeliveryDestinationConfiguration : IEntityTypeConfiguration<DeliveryDestination>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<DeliveryDestination> builder)
    {
        builder.ToTable("DeliveryDestinations", t => t.HasComment("納入先マスタ"));
        builder.ConfigureAudit();
        builder.HasIndex(d => new { d.CustomerId, d.Code }).IsUnique();
        builder.Property(d => d.Code).HasMaxLength(10).IsRequired();
        builder.Property(d => d.Name).HasMaxLength(100).IsRequired();
        builder.Property(d => d.PostalCode).HasMaxLength(8);
        builder.Property(d => d.Address).HasMaxLength(200);
        builder.Property(d => d.Phone).HasMaxLength(20);
        builder.HasOne<Customer>().WithMany().HasForeignKey(d => d.CustomerId).OnDelete(DeleteBehavior.Restrict);
    }
}

/// <summary>銀行（支店）マスタのテーブル定義。</summary>
internal sealed class BankBranchConfiguration : IEntityTypeConfiguration<BankBranch>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<BankBranch> builder)
    {
        builder.ToTable("BankBranches", t => t.HasComment("銀行（支店）マスタ"));
        builder.ConfigureAudit();
        builder.HasIndex(b => new { b.BankCode, b.BranchCode }).IsUnique();
        builder.Property(b => b.BankCode).HasMaxLength(BankBranch.BankCodeLength).IsRequired();
        builder.Property(b => b.BankName).HasMaxLength(BankBranch.NameMaxLength).IsRequired();
        builder.Property(b => b.BranchCode).HasMaxLength(BankBranch.BranchCodeLength).IsRequired();
        builder.Property(b => b.BranchName).HasMaxLength(BankBranch.NameMaxLength).IsRequired();
    }
}

/// <summary>仕入先マスタのテーブル定義。</summary>
internal sealed class SupplierConfiguration : IEntityTypeConfiguration<Supplier>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<Supplier> builder)
    {
        builder.ToTable("Suppliers", t =>
        {
            t.HasComment("仕入先マスタ");
            t.HasCheckConstraint("CK_Suppliers_ClosingDay", "[ClosingDayValue] BETWEEN 1 AND 28 OR [ClosingDayValue] = 99");
            t.HasCheckConstraint("CK_Suppliers_PaymentDay", "[PaymentDayValue] BETWEEN 1 AND 28 OR [PaymentDayValue] = 99");
        });
        builder.ConfigureAudit();

        builder.HasIndex(s => s.Code).IsUnique();
        builder.Property(s => s.Code).HasMaxLength(Supplier.CodeMaxLength).IsRequired().HasComment("仕入先コード");
        builder.Property(s => s.Name).HasMaxLength(Supplier.NameMaxLength).IsRequired().HasComment("仕入先名");
        builder.Property(s => s.NameKana).HasMaxLength(Supplier.NameMaxLength);
        builder.Property(s => s.InvoiceRegistrationNumber).HasMaxLength(14).HasComment("適格請求書発行事業者の登録番号（T＋13桁。空は登録なし）");
        builder.Property(s => s.ClosingDayValue).HasComment("締日（1-28、99=末日）");
        builder.Property(s => s.PaymentMonthOffset).HasComment("支払月（0=当月、1=翌月…）");
        builder.Property(s => s.PaymentDayValue).HasComment("支払日（1-28、99=末日）");
        builder.Property(s => s.TaxRounding).HasComment("消費税の端数処理（null=会社の設定）");
    }
}

/// <summary>倉庫マスタのテーブル定義。</summary>
internal sealed class WarehouseConfiguration : IEntityTypeConfiguration<Warehouse>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<Warehouse> builder)
    {
        builder.ToTable("Warehouses", t => t.HasComment("倉庫マスタ"));
        builder.ConfigureAudit();

        builder.HasIndex(w => w.Code).IsUnique();
        builder.Property(w => w.Code).HasMaxLength(Warehouse.CodeMaxLength).IsRequired().HasComment("倉庫コード");
        builder.Property(w => w.Name).HasMaxLength(Warehouse.NameMaxLength).IsRequired().HasComment("倉庫名");
    }
}

/// <summary>自社の銀行口座マスタのテーブル定義。</summary>
internal sealed class BankAccountConfiguration : IEntityTypeConfiguration<BankAccount>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<BankAccount> builder)
    {
        builder.ToTable("BankAccounts", t => t.HasComment("自社の銀行口座マスタ"));
        builder.ConfigureAudit();
        builder.HasIndex(a => a.Code).IsUnique();
        builder.HasIndex(a => new { a.BankBranchId, a.DepositType, a.AccountNumber }).IsUnique();
        builder.Property(a => a.Code).HasMaxLength(BankAccount.CodeMaxLength).IsRequired();
        builder.Property(a => a.DepositType).HasComment("預金の種別（1=普通、2=当座）");
        builder.Property(a => a.AccountNumber).HasMaxLength(BankAccount.AccountNumberMaxLength).IsRequired();
        builder.Property(a => a.HolderName).HasMaxLength(BankAccount.HolderNameMaxLength).IsRequired();
        builder.HasOne<BankBranch>().WithMany().HasForeignKey(a => a.BankBranchId).OnDelete(DeleteBehavior.Restrict);
    }
}

/// <summary>明細の区分マスタのテーブル定義。</summary>
internal sealed class LineCategoryConfiguration : IEntityTypeConfiguration<LineCategory>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<LineCategory> builder)
    {
        builder.ToTable("LineCategories", t => t.HasComment("明細の区分マスタ"));
        builder.ConfigureAudit();
        builder.HasIndex(c => new { c.SlipKind, c.Code }).IsUnique();
        builder.Property(c => c.SlipKind).HasComment("伝票（1=受注、2=売上）");
        builder.Property(c => c.Code).HasMaxLength(10).IsRequired();
        builder.Property(c => c.Name).HasMaxLength(LineCategory.NameMaxLength).IsRequired();
        builder.Property(c => c.Behavior).HasComment("扱い（1=通常、2=値引き、3=サンプル、4=送料・手数料、5=諸口）");
    }
}

/// <summary>休日マスタのテーブル定義。</summary>
internal sealed class HolidayConfiguration : IEntityTypeConfiguration<Holiday>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<Holiday> builder)
    {
        builder.ToTable("Holidays", t => t.HasComment("休日マスタ"));
        builder.ConfigureAudit();
        builder.HasIndex(h => h.Date).IsUnique();
        builder.Property(h => h.Date).HasComment("休日の日付");
        builder.Property(h => h.Name).HasMaxLength(Holiday.NameMaxLength).IsRequired();
    }
}

/// <summary>部署マスタのテーブル定義。</summary>
internal sealed class DepartmentConfiguration : IEntityTypeConfiguration<Department>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<Department> builder)
    {
        builder.ToTable("Departments", t => t.HasComment("部署マスタ"));
        builder.ConfigureAudit();
        builder.HasIndex(d => d.Code).IsUnique();
        builder.Property(d => d.Code).HasMaxLength(10).IsRequired();
        builder.Property(d => d.Name).HasMaxLength(Department.NameMaxLength).IsRequired();
    }
}

/// <summary>社員マスタのテーブル定義。</summary>
internal sealed class EmployeeConfiguration : IEntityTypeConfiguration<Employee>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<Employee> builder)
    {
        builder.ToTable("Employees", t => t.HasComment("社員マスタ"));
        builder.ConfigureAudit();
        builder.HasIndex(e => e.Code).IsUnique();
        builder.HasIndex(e => e.UserName).IsUnique().HasFilter("[UserName] IS NOT NULL");
        builder.Property(e => e.Code).HasMaxLength(10).IsRequired();
        builder.Property(e => e.Name).HasMaxLength(50).IsRequired();
        builder.Property(e => e.NameKana).HasMaxLength(50);
        builder.Property(e => e.UserName).HasMaxLength(256).HasComment("ログインユーザー名");
        builder.HasOne<Department>().WithMany().HasForeignKey(e => e.DepartmentId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<SealImage>().WithMany().HasForeignKey(e => e.SealImageId).OnDelete(DeleteBehavior.Restrict);
    }
}

/// <summary>勘定科目マスタのテーブル定義。</summary>
internal sealed class AccountConfiguration : IEntityTypeConfiguration<Account>
{
    /// <inheritdoc/>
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
