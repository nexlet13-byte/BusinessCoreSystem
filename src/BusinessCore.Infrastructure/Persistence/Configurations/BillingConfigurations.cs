using BusinessCore.Domain.Billing;
using BusinessCore.Domain.Masters;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BusinessCore.Infrastructure.Persistence.Configurations;

/// <summary>入金のテーブル定義。</summary>
internal sealed class ReceiptConfiguration : IEntityTypeConfiguration<Receipt>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<Receipt> builder)
    {
        builder.ToTable("Receipts", t => t.HasComment("入金"));
        builder.ConfigureAudit();

        builder.HasIndex(r => r.ReceiptNumber).IsUnique();
        builder.HasIndex(r => new { r.CustomerId, r.ReceiptDate });
        builder.Property(r => r.ReceiptNumber).HasMaxLength(10).IsRequired().HasComment("入金番号");
        builder.Property(r => r.CustomerId).HasComment("請求先");
        builder.Property(r => r.ReceiptDate).HasComment("入金日");
        builder.Property(r => r.Total).HasPrecision(18, 0).HasComment("消し込む売掛金の合計（取消はマイナス）");
        builder.HasMany(r => r.Lines).WithOne().HasForeignKey(l => l.ReceiptId).OnDelete(DeleteBehavior.Cascade);
        builder.Property(r => r.Note).HasMaxLength(200);
        builder.Property(r => r.ReversalOfId).HasComment("取消の場合の元の入金");
        builder.Property(r => r.IsReversed).HasComment("取り消された");
        builder.Property(r => r.InvoiceId).HasComment("この入金を載せた請求書");
        builder.Property(r => r.JournalEntryId).HasComment("入金の仕訳");
        builder.Property(r => r.SalesSlipId).HasComment("現金売りの売上伝票（売上と同時に登録した入金。手で登録した入金は null）");
        builder.HasIndex(r => r.SalesSlipId);

        builder.HasOne<Customer>().WithMany().HasForeignKey(r => r.CustomerId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Receipt>().WithOne().HasForeignKey<Receipt>(r => r.ReversalOfId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne(r => r.Invoice).WithMany().HasForeignKey(r => r.InvoiceId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne(r => r.SalesSlip).WithMany().HasForeignKey(r => r.SalesSlipId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne(r => r.JournalEntry).WithOne().HasForeignKey<Receipt>(r => r.JournalEntryId).OnDelete(DeleteBehavior.Restrict);
    }
}

/// <summary>入金明細のテーブル定義。</summary>
internal sealed class ReceiptLineConfiguration : IEntityTypeConfiguration<ReceiptLine>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<ReceiptLine> builder)
    {
        builder.ToTable("ReceiptLines", t => t.HasComment("入金明細"));
        builder.HasIndex(l => new { l.ReceiptId, l.LineNo }).IsUnique();
        builder.Property(l => l.Behavior).HasComment("扱い（11=現金、12=振込、13=小切手、14=手形、15=電子記録債権、16=相殺、17=手数料、18=値引き、19=売上割引、20=差額、21=前受金充当、22=貸倒れ）");
        builder.Property(l => l.CategoryName).HasMaxLength(LineCategory.NameMaxLength).IsRequired().HasComment("区分名");
        builder.Property(l => l.Amount).HasPrecision(18, 0).HasComment("消し込む金額（取消はマイナス）");
        builder.Property(l => l.TaxCategory).HasComment("値引き・売上割引・貸倒れの税区分");
        builder.Property(l => l.TaxAmount).HasPrecision(18, 0).HasComment("金額に含まれる消費税");
        builder.Property(l => l.OccurredOn).HasComment("貸倒れにした売掛金の発生日（貸倒れのみ）");
        builder.Property(l => l.BankAccountId).HasComment("振込先の自社の銀行口座（振込のみ）");
        builder.Property(l => l.SupplierId).HasComment("相殺する買掛金の仕入先（相殺のみ）");
        builder.HasOne<Supplier>().WithMany().HasForeignKey(l => l.SupplierId).OnDelete(DeleteBehavior.Restrict);
        builder.Property(l => l.Note).HasMaxLength(100);
        builder.HasOne<BankAccount>().WithMany().HasForeignKey(l => l.BankAccountId).OnDelete(DeleteBehavior.Restrict);
    }
}

/// <summary>請求書のテーブル定義。</summary>
internal sealed class InvoiceConfiguration : IEntityTypeConfiguration<Invoice>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<Invoice> builder)
    {
        builder.ToTable("Invoices", t => t.HasComment("請求書"));
        builder.ConfigureAudit();

        builder.HasIndex(i => i.InvoiceNumber).IsUnique();
        // 同じ請求先を同じ締日で二重に締めない（都度締めと取り消した請求書は除く）。
        builder.HasIndex(i => new { i.CustomerId, i.ClosingDate }).IsUnique()
            .HasFilter("[Status] = 1 AND [IsPerTransaction] = 0");
        // 請求先ごとの「いちばん新しい請求書」を探す問い合わせ（入金残一覧・請求の締め）用。上の一意の索引は、条件付きなので使えない。
        builder.HasIndex(i => new { i.CustomerId, i.Status, i.ClosingDate, i.InvoiceNumber });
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
        builder.Property(i => i.IncludedTaxAdjustment).HasPrecision(18, 0).HasComment("消費税の調整額のうち、内税の明細に含まれる消費税の差（売上と仮受消費税の間で動かす分）");
        builder.Property(i => i.TaxBasis).HasComment("消費税の根拠（1=請求単位、2=伝票単位、3=その他）");
        builder.Property(i => i.MigrationFrom).HasComment("移行前の期間の開始日");
        builder.Property(i => i.MigrationTo).HasComment("移行前の期間の終了日");
        builder.Property(i => i.MigrationSales).HasPrecision(18, 0).HasComment("移行前の売上（税込。今回売上額に含む）");
        builder.Property(i => i.MigrationReceipts).HasPrecision(18, 0).HasComment("移行前の入金（入金額に含む）");
        builder.Property(i => i.JournalEntryId).HasComment("消費税の調整仕訳");
        builder.Property(i => i.CancelJournalEntryId).HasComment("締め取消の赤仕訳");
        builder.Property(i => i.PrintSnapshot).HasComment("締めた時点の、請求書に印字するマスタの内容（JSON）");
        builder.Ignore(i => i.CarriedOver);
        builder.Ignore(i => i.BilledAmount);

        builder.HasOne<Customer>().WithMany().HasForeignKey(i => i.CustomerId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne(i => i.JournalEntry).WithOne().HasForeignKey<Invoice>(i => i.JournalEntryId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne(i => i.CancelJournalEntry).WithOne().HasForeignKey<Invoice>(i => i.CancelJournalEntryId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasMany(i => i.Taxes).WithOne().HasForeignKey(t => t.InvoiceId).OnDelete(DeleteBehavior.Cascade);
    }
}

/// <summary>開始残高のテーブル定義。</summary>
internal sealed class OpeningBalanceConfiguration : IEntityTypeConfiguration<OpeningBalance>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<OpeningBalance> builder)
    {
        builder.ToTable("OpeningBalances", t => t.HasComment("得意先の開始残高"));
        builder.ConfigureAudit();

        // 有効な開始残高は、請求先ごとに1件（取り消したものは除く）。
        builder.HasIndex(o => o.CustomerId).IsUnique().HasFilter("[Status] = 1");
        builder.Property(o => o.CustomerId).HasComment("請求先");
        builder.Property(o => o.ClosingDate).HasComment("基準日（前のシステムで最後に締めた日）");
        builder.Property(o => o.CutoverDate).HasComment("切替日（月末）");
        builder.Property(o => o.BillingBalance).HasPrecision(18, 0).HasComment("請求残高");
        builder.Property(o => o.ReceivedAfterClosing).HasPrecision(18, 0).HasComment("基準日の翌日から切替日までの入金");
        builder.Property(o => o.MonthEndBalance).HasPrecision(18, 0).HasComment("月末残高");
        builder.Property(o => o.Status).HasComment("状態（1=有効、9=取消）");
        builder.Property(o => o.JournalEntryId).HasComment("開始残高の仕訳");
        builder.Property(o => o.CancelJournalEntryId).HasComment("取消の赤仕訳");
        builder.Ignore(o => o.MigrationSales);
        builder.Ignore(o => o.Migration);

        builder.HasOne<Customer>().WithMany().HasForeignKey(o => o.CustomerId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne(o => o.JournalEntry).WithOne().HasForeignKey<OpeningBalance>(o => o.JournalEntryId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne(o => o.CancelJournalEntry).WithOne().HasForeignKey<OpeningBalance>(o => o.CancelJournalEntryId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}

/// <summary>貸倒引当金の設定のテーブル定義。</summary>
internal sealed class AllowanceProvisionConfiguration : IEntityTypeConfiguration<AllowanceProvision>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<AllowanceProvision> builder)
    {
        builder.ToTable("AllowanceProvisions", t => t.HasComment("貸倒引当金の設定（差額補充法）"));
        builder.ConfigureAudit();

        // 有効な設定は、月末ごとに1件（取り消したものは除く）。
        builder.HasIndex(p => p.AsOfDate).IsUnique().HasFilter("[Status] = 1");
        builder.Property(p => p.AsOfDate).HasComment("対象の月末");
        builder.Property(p => p.RateCurrent).HasPrecision(5, 2).HasComment("当月の率（%）");
        builder.Property(p => p.RateOneMonth).HasPrecision(5, 2).HasComment("1か月前の率（%）");
        builder.Property(p => p.RateTwoMonths).HasPrecision(5, 2).HasComment("2か月前の率（%）");
        builder.Property(p => p.RateThreeMonthsOrMore).HasPrecision(5, 2).HasComment("3か月以上前の率（%）");
        builder.Property(p => p.TargetCurrent).HasPrecision(18, 0).HasComment("当月の対象の売掛金");
        builder.Property(p => p.TargetOneMonth).HasPrecision(18, 0).HasComment("1か月前の対象の売掛金");
        builder.Property(p => p.TargetTwoMonths).HasPrecision(18, 0).HasComment("2か月前の対象の売掛金");
        builder.Property(p => p.TargetThreeMonthsOrMore).HasPrecision(18, 0).HasComment("3か月以上前の対象の売掛金");
        builder.Property(p => p.RequiredAmount).HasPrecision(18, 0).HasComment("必要額");
        builder.Property(p => p.BalanceBefore).HasPrecision(18, 0).HasComment("設定前の貸倒引当金の残高");
        builder.Property(p => p.Adjustment).HasPrecision(18, 0).HasComment("差額（プラスは繰入、マイナスは戻入）");
        builder.Property(p => p.Status).HasComment("状態（1=有効、9=取消）");
        builder.Property(p => p.JournalEntryId).HasComment("設定の仕訳");
        builder.Property(p => p.CancelJournalEntryId).HasComment("取消の赤仕訳");
        builder.Ignore(p => p.Rates);
        builder.Ignore(p => p.Targets);

        builder.HasOne(p => p.JournalEntry).WithOne().HasForeignKey<AllowanceProvision>(p => p.JournalEntryId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne(p => p.CancelJournalEntry).WithOne().HasForeignKey<AllowanceProvision>(p => p.CancelJournalEntryId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}

/// <summary>貸倒引当金の開始残高のテーブル定義。</summary>
internal sealed class AllowanceOpeningBalanceConfiguration : IEntityTypeConfiguration<AllowanceOpeningBalance>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<AllowanceOpeningBalance> builder)
    {
        builder.ToTable("AllowanceOpeningBalances", t => t.HasComment("貸倒引当金の開始残高（前のシステムから引き継ぐ残高。会社全体で1つ）"));
        builder.ConfigureAudit();

        // 有効な開始残高は1件だけ（取り消したものは除く）。
        builder.HasIndex(b => b.Status).IsUnique().HasFilter("[Status] = 1").HasDatabaseName("IX_AllowanceOpeningBalances_Active");
        builder.Property(b => b.CutoverDate).HasComment("切替日（月末）");
        builder.Property(b => b.Amount).HasPrecision(18, 0).HasComment("引き継ぐ貸倒引当金の残高");
        builder.Property(b => b.Status).HasComment("状態（1=有効、9=取消）");
        builder.Property(b => b.JournalEntryId).HasComment("開始残高の仕訳");
        builder.Property(b => b.CancelJournalEntryId).HasComment("取消の赤仕訳");

        builder.HasOne(b => b.JournalEntry).WithOne().HasForeignKey<AllowanceOpeningBalance>(b => b.JournalEntryId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne(b => b.CancelJournalEntry).WithOne().HasForeignKey<AllowanceOpeningBalance>(b => b.CancelJournalEntryId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}

/// <summary>請求書の税率ごとの消費税のテーブル定義。</summary>
internal sealed class InvoiceTaxConfiguration : IEntityTypeConfiguration<InvoiceTax>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<InvoiceTax> builder)
    {
        builder.ToTable("InvoiceTaxes", t => t.HasComment("請求書の税率ごとの消費税"));
        builder.HasIndex(t => new { t.InvoiceId, t.TaxCategory, t.TaxRate }).IsUnique();
        builder.Property(t => t.TaxRate).HasPrecision(5, 4).HasComment("税率（0.1=10%）");
        builder.Property(t => t.AmountExcludingTax).HasPrecision(18, 0);
        builder.Property(t => t.InclusiveAmount).HasPrecision(18, 0).HasComment("内税（税込単価）の明細の金額の合計（税込）");
        builder.Property(t => t.IncludedTaxAmount).HasPrecision(18, 0).HasComment("内税の明細に含まれる消費税");
        builder.Ignore(t => t.ExclusiveAmount);
        builder.Property(t => t.TaxAmount).HasPrecision(18, 0);
    }
}

/// <summary>未消込の入金のテーブル定義。</summary>
internal sealed class UnmatchedReceiptConfiguration : IEntityTypeConfiguration<UnmatchedReceipt>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<UnmatchedReceipt> builder)
    {
        builder.ToTable("UnmatchedReceipts", t => t.HasComment("未消込の入金（入金消込のバッチが預けた、人が確定する銀行の入金）"));
        builder.ConfigureAudit();
        builder.HasIndex(r => r.SubmissionToken).IsUnique();
        builder.HasIndex(r => r.ReceiptId).IsUnique().HasFilter("[ReceiptId] IS NOT NULL");
        builder.HasIndex(r => new { r.Status, r.ReceiptDate });
        builder.HasOne<Customer>().WithMany().HasForeignKey(r => r.CandidateCustomerId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<BankAccount>().WithMany().HasForeignKey(r => r.BankAccountId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Receipt>().WithMany().HasForeignKey(r => r.ReceiptId).OnDelete(DeleteBehavior.Restrict);
        builder.Property(r => r.SubmissionToken).HasComment("送信番号（入金明細1行ごとの固定の番号。確定のとき、入金の送信番号にも使う）");
        builder.Property(r => r.Source).HasMaxLength(UnmatchedReceipt.SourceMaxLength).IsRequired().HasComment("取込元の識別（銀行・口座・ファイル）");
        builder.Property(r => r.LineNo).HasComment("取込元のファイルの行番号");
        builder.Property(r => r.ReceiptDate).HasComment("入金日");
        builder.Property(r => r.Amount).HasPrecision(18, 0).HasComment("入金額");
        builder.Property(r => r.PayerName).HasMaxLength(UnmatchedReceipt.PayerNameMaxLength).IsRequired().HasComment("振込人名（銀行の明細のとおり）");
        builder.Property(r => r.NormalizedName).HasMaxLength(UnmatchedReceipt.PayerNameMaxLength).IsRequired().HasComment("正規化した振込人名");
        builder.Property(r => r.CandidateCustomerId).HasComment("候補の請求先（特定できなければ空）");
        builder.Property(r => r.BankAccountId).HasComment("入金先の自社の銀行口座");
        builder.Property(r => r.Reason).HasMaxLength(UnmatchedReceipt.ReasonMaxLength).IsRequired().HasComment("預けた理由");
        builder.Property(r => r.Status).HasComment("状態（1=未確定、2=確定、3=却下）");
        builder.Property(r => r.ReceiptId).HasComment("確定して登録した入金");
        builder.Property(r => r.ProcessedAt).HasComment("確定・却下した日時（UTC）");
        builder.Property(r => r.ProcessedBy).HasMaxLength(256).HasComment("確定・却下したユーザー");
        builder.Property(r => r.Note).HasMaxLength(UnmatchedReceipt.ReasonMaxLength).HasComment("却下の理由");
    }
}
/// <summary>振込名義のテーブル定義。</summary>
internal sealed class CustomerPayerAliasConfiguration : IEntityTypeConfiguration<CustomerPayerAlias>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<CustomerPayerAlias> builder)
    {
        builder.ToTable("CustomerPayerAliases", t => t.HasComment("振込名義（人が確定した、振込人名と請求先の組）"));
        builder.ConfigureAudit();
        builder.HasIndex(a => a.NormalizedName).IsUnique();
        builder.HasIndex(a => a.CustomerId);
        builder.HasOne<Customer>().WithMany().HasForeignKey(a => a.CustomerId).OnDelete(DeleteBehavior.Restrict);
        builder.Property(a => a.CustomerId).HasComment("請求先");
        builder.Property(a => a.PayerName).HasMaxLength(CustomerPayerAlias.PayerNameMaxLength).IsRequired().HasComment("振込人名（銀行の明細のとおり。表示用）");
        builder.Property(a => a.NormalizedName).HasMaxLength(CustomerPayerAlias.PayerNameMaxLength).IsRequired().HasComment("正規化した振込人名（一意）");
    }
}
