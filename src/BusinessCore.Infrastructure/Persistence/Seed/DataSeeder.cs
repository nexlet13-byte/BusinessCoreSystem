using System.Security.Cryptography;
using BusinessCore.Application.Common;
using BusinessCore.Domain.Accounting;
using BusinessCore.Domain.Masters;
using BusinessCore.Domain.Permissions;
using BusinessCore.Domain.Tax;
using BusinessCore.Infrastructure.Identity;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace BusinessCore.Infrastructure.Persistence.Seed;

/// <summary>
/// 初期データ投入。何度実行しても同じ結果になる（すでにあるデータは追加しない）。
/// </summary>
public sealed partial class DataSeeder(
    BusinessCoreDbContext db,
    UserManager<AppUser> userManager,
    RoleManager<IdentityRole> roleManager,
    ILogger<DataSeeder> logger)
{
    /// <summary>デモユーザー（ログイン画面のボタンからパスワードなしでログインできる）。</summary>
    public static readonly IReadOnlyList<(string UserName, string DisplayName, string? Role, string Label, string Description)> DemoUsers =
    [
        ("admin@demo.local", "管理 太郎", Roles.Admin, "管理者", "すべての機能を操作でき、権限も設定できます"),
        ("sales@demo.local", "営業 花子", null, "営業部", "得意先・商品・受注・出荷を担当します（部署の権限）"),
        ("accounting@demo.local", "経理 一郎", null, "経理部", "請求・入金・仕訳・勘定科目を担当します（部署の権限）"),
    ];

    /// <summary>初期データを投入する。</summary>
    /// <param name="includeSampleData">サンプルのマスタも入れるか。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>非同期の処理。</returns>
    public async Task SeedAsync(bool includeSampleData, CancellationToken ct = default)
    {
        await SeedRolesAndUsersAsync();
        await SeedAccountsAsync(ct);
        await SeedCompanyProfileAsync(ct);
        await SeedUnitsAsync(ct);
        await SeedEmployeesAsync(ct);
        await SeedAccessRulesAsync(ct);
        await SeedHolidaysAsync(ct);
        await SeedLineCategoriesAsync(ct);
        await SeedSalesCategoriesAsync(ct);
        await SeedReceiptCategoriesAsync(ct);
        if (includeSampleData)
        {
            await SeedSampleMastersAsync(ct);
        }
    }

    /// <summary>ロールとデモユーザーを登録する。</summary>
    /// <returns>非同期の処理。</returns>
    private async Task SeedRolesAndUsersAsync()
    {
        foreach (var role in new[] { Roles.Admin })
        {
            if (!await roleManager.RoleExistsAsync(role))
            {
                await roleManager.CreateAsync(new IdentityRole(role));
            }
        }

        foreach (var (userName, displayName, role, _, _) in DemoUsers)
        {
            if (await userManager.FindByNameAsync(userName) is not null)
            {
                continue;
            }

            var user = new AppUser { UserName = userName, Email = userName, EmailConfirmed = true, DisplayName = displayName };

            // デモユーザーはボタンでログインするため、パスワードは推測できない乱数にしておく。
            var password = "Demo!1" + Convert.ToBase64String(RandomNumberGenerator.GetBytes(24));
            var result = await userManager.CreateAsync(user, password);
            if (!result.Succeeded)
            {
                throw new InvalidOperationException(
                    $"デモユーザー {userName} を作成できません: {string.Join(", ", result.Errors.Select(e => e.Description))}");
            }

            if (role is not null)
            {
                await userManager.AddToRoleAsync(user, role);
            }

            LogUserCreated(userName, role ?? "部署の権限");
        }
    }

    /// <summary>勘定科目を登録する。</summary>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>非同期の処理。</returns>
    private async Task SeedAccountsAsync(CancellationToken ct)
    {
        // 簿記2級の範囲で使う主な勘定科目。IsSystem=true は仕訳の自動生成で使う科目。
        (string Code, string Name, AccountCategory Category, bool IsContra, bool IsSystem)[] accounts =
        [
            (SystemAccountCodes.Cash, "現金", AccountCategory.Asset, false, true),
            (SystemAccountCodes.CurrentDeposit, "当座預金", AccountCategory.Asset, false, true),
            (SystemAccountCodes.OrdinaryDeposit, "普通預金", AccountCategory.Asset, false, true),
            (SystemAccountCodes.AccountsReceivable, "売掛金", AccountCategory.Asset, false, true),
            (SystemAccountCodes.ElectronicallyRecordedReceivables, "電子記録債権", AccountCategory.Asset, false, true),
            (SystemAccountCodes.NotesReceivable, "受取手形", AccountCategory.Asset, false, true),
            (SystemAccountCodes.AllowanceForDoubtfulAccounts, "貸倒引当金", AccountCategory.Asset, true, true),
            (SystemAccountCodes.Merchandise, "商品", AccountCategory.Asset, false, true),
            ("1320", "製品", AccountCategory.Asset, false, false),
            ("1330", "仕掛品", AccountCategory.Asset, false, false),
            ("1340", "材料", AccountCategory.Asset, false, false),
            (SystemAccountCodes.ProvisionalTaxPaid, "仮払消費税", AccountCategory.Asset, false, true),
            (SystemAccountCodes.AccountsPayable, "買掛金", AccountCategory.Liability, false, true),
            ("2120", "支払手形", AccountCategory.Liability, false, false),
            ("2130", "電子記録債務", AccountCategory.Liability, false, false),
            (SystemAccountCodes.ProvisionalTaxReceived, "仮受消費税", AccountCategory.Liability, false, true),
            ("2220", "未払消費税", AccountCategory.Liability, false, false),
            ("3110", "資本金", AccountCategory.NetAssets, false, false),
            ("3120", "繰越利益剰余金", AccountCategory.NetAssets, false, false),
            (SystemAccountCodes.OpeningBalance, "開始残高", AccountCategory.NetAssets, false, true),
            (SystemAccountCodes.Sales, "売上", AccountCategory.Revenue, false, true),
            (SystemAccountCodes.CostOfSales, "売上原価", AccountCategory.Expense, false, true),
            (SystemAccountCodes.Purchases, "仕入", AccountCategory.Expense, false, true),
            (SystemAccountCodes.ProvisionForDoubtfulAccounts, "貸倒引当金繰入", AccountCategory.Expense, false, true),
            (SystemAccountCodes.BadDebtLoss, "貸倒損失", AccountCategory.Expense, false, true),
            ("5330", "棚卸減耗損", AccountCategory.Expense, false, false),
            ("5340", "商品評価損", AccountCategory.Expense, false, false),
            (SystemAccountCodes.BankCharges, "支払手数料", AccountCategory.Expense, false, true),
            (SystemAccountCodes.SalesCashDiscount, "売上割引", AccountCategory.Expense, false, true),
            (SystemAccountCodes.MiscellaneousLoss, "雑損失", AccountCategory.Expense, false, true),
            (SystemAccountCodes.MiscellaneousIncome, "雑収入", AccountCategory.Revenue, false, true),
            (SystemAccountCodes.AllowanceReversal, "貸倒引当金戻入", AccountCategory.Revenue, false, true),
            (SystemAccountCodes.AdvancesReceived, "前受金", AccountCategory.Liability, false, true),
            (SystemAccountCodes.PurchasePriceVariance, "仕入価格差異", AccountCategory.Expense, false, true),
            (SystemAccountCodes.SampleExpense, "見本品費", AccountCategory.Expense, false, true),
            (SystemAccountCodes.WithholdingTaxPayable, "預り金（源泉所得税）", AccountCategory.Liability, false, true),
            (SystemAccountCodes.ResidentTaxPayable, "預り金（住民税）", AccountCategory.Liability, false, true),
            (SystemAccountCodes.SocialInsurancePayable, "預り金（社会保険料）", AccountCategory.Liability, false, true),
            (SystemAccountCodes.EmploymentInsurancePayable, "預り金（雇用保険料）", AccountCategory.Liability, false, true),
            (SystemAccountCodes.AccruedLaborInsurance, "未払費用（労働保険料）", AccountCategory.Liability, false, true),
            (SystemAccountCodes.SalaryExpense, "給料手当", AccountCategory.Expense, false, true),
            (SystemAccountCodes.StatutoryWelfare, "法定福利費", AccountCategory.Expense, false, true),
        ];

        var existing = await db.Accounts.Select(a => a.Code).ToListAsync(ct);
        var order = 0;
        foreach (var a in accounts)
        {
            order += 10;
            if (existing.Contains(a.Code))
            {
                continue;
            }

            db.Accounts.Add(new Account
            {
                Code = a.Code, Name = a.Name, Category = a.Category, IsContra = a.IsContra, IsSystem = a.IsSystem, DisplayOrder = order,
            });
        }

        await db.SaveChangesAsync(ct);
    }

    /// <summary>自社情報を登録する。</summary>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>非同期の処理。</returns>
    private async Task SeedCompanyProfileAsync(CancellationToken ct)
    {
        if (await db.CompanyProfiles.AnyAsync(ct))
        {
            // 以前の初期値（検査用数字が合わない T0000000000000）が残っていれば、正しい初期値に直す。
            await db.CompanyProfiles
                .Where(p => p.InvoiceRegistrationNumber == "T0000000000000")
                .ExecuteUpdateAsync(s => s.SetProperty(p => p.InvoiceRegistrationNumber, "T9000000000000"), ct);
            return;
        }

        db.CompanyProfiles.Add(new CompanyProfile
        {
            Name = "株式会社サンプル商事（デモ）",
            InvoiceRegistrationNumber = "T9000000000000",
            PostalCode = "100-0001",
            Address = "東京都千代田区（デモ用の架空住所）",
            Phone = "03-0000-0000",
            BankAccount = "デモ銀行 本店 普通 0000000 カ）サンプルショウジ",
            TaxRounding = RoundingMode.Floor,
        });
        await db.SaveChangesAsync(ct);
    }

    /// <summary>デモユーザーに紐づく社員と部署。社員に紐づいていないデモユーザーの分だけ追加する。</summary>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>非同期の処理。</returns>
    private async Task SeedEmployeesAsync(CancellationToken ct)
    {
        (string UserName, string Code, string DepartmentCode, string DepartmentName)[] employees =
        [
            ("admin@demo.local", "E001", "900", "管理部"),
            ("sales@demo.local", "E002", "100", "営業部"),
            ("accounting@demo.local", "E003", "200", "経理部"),
        ];

        foreach (var (userName, code, departmentCode, departmentName) in employees)
        {
            if (await db.Employees.AnyAsync(e => e.UserName == userName || e.Code == code, ct))
            {
                continue;
            }

            var department = await db.Departments.FirstOrDefaultAsync(d => d.Code == departmentCode, ct);
            if (department is null)
            {
                department = new Department { Code = departmentCode, Name = departmentName };
                db.Departments.Add(department);
                await db.SaveChangesAsync(ct);
            }

            db.Employees.Add(new Employee
            {
                Code = code,
                Name = DemoUsers.Single(u => u.UserName == userName).DisplayName,
                DepartmentId = department.Id,
                UserName = userName,
            });
            await db.SaveChangesAsync(ct);
        }
    }

    /// <summary>
    /// デモの部署の標準の権限。以前のロール（営業・経理・管理）の動きを再現する。
    /// 足りない機能の行だけを足す（画面で変えた設定を上書きしない。機能が増えたときも、既存の行は変えない）。
    /// </summary>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>非同期の処理。</returns>
    private async Task SeedAccessRulesAsync(CancellationToken ct)
    {
        const PermissionLevel v = PermissionLevel.View;
        const PermissionLevel e = PermissionLevel.Edit;
        const PermissionLevel c = PermissionLevel.Cancel;
        PermissionLevel[] all = [v, e, c];
        PermissionLevel[] editing = [v, e];

        var common = new Dictionary<PermissionFeature, PermissionLevel[]>
        {
            [PermissionFeature.Customers] = [v], [PermissionFeature.Products] = [v], [PermissionFeature.Units] = [v],
            [PermissionFeature.OrganizationMasters] = [v], [PermissionFeature.Holidays] = [v], [PermissionFeature.Company] = [v],
            [PermissionFeature.SalesOrders] = [v], [PermissionFeature.SalesSlips] = [v], [PermissionFeature.Invoices] = [v],
            [PermissionFeature.Receipts] = [v], [PermissionFeature.Ledgers] = [v], [PermissionFeature.Accounts] = [v],
        };

        var sales = new Dictionary<PermissionFeature, PermissionLevel[]>(common)
        {
            [PermissionFeature.Customers] = all, [PermissionFeature.Products] = all, [PermissionFeature.Units] = all,
            [PermissionFeature.SalesOrders] = all, [PermissionFeature.SalesSlips] = all,
        };
        var accounting = new Dictionary<PermissionFeature, PermissionLevel[]>(common)
        {
            [PermissionFeature.Company] = editing, [PermissionFeature.Holidays] = all,
            [PermissionFeature.Invoices] = all, [PermissionFeature.Receipts] = all,
        };
        var administration = PermissionFeatures.All.ToDictionary(f => f, f => all);

        foreach (var (code, rules) in new[] { ("100", sales), ("200", accounting), ("900", administration) })
        {
            var department = await db.Departments.FirstOrDefaultAsync(d => d.Code == code, ct);
            if (department is null)
            {
                continue;
            }

            // 機能が増えたときは、足りない機能の行だけを足す（既存の設定は変えない）。足す行の既定は禁止（管理部門だけ全許可）。
            var existing = await db.DepartmentAccessRules.Where(r => r.DepartmentId == department.Id).Select(r => r.Feature).ToListAsync(ct);
            foreach (var feature in PermissionFeatures.All.Where(f => !existing.Contains(f)))
            {
                var levels = rules.GetValueOrDefault(feature) ?? [];
                var set = new PermissionSet(levels.Contains(v), levels.Contains(e), levels.Contains(c)).Normalize(feature);
                db.DepartmentAccessRules.Add(new DepartmentAccessRule
                {
                    DepartmentId = department.Id, Feature = feature, CanView = set.View, CanEdit = set.Edit, CanCancel = set.Cancel,
                });
            }
        }

        await db.SaveChangesAsync(ct);
    }

    /// <summary>受注の区分を登録する。</summary>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>非同期の処理。</returns>
    private async Task SeedLineCategoriesAsync(CancellationToken ct)
    {
        if (await db.LineCategories.AnyAsync(c => c.SlipKind == SlipKind.SalesOrder, ct))
        {
            return;
        }

        (string Code, string Name, LineBehavior Behavior)[] categories =
        [
            ("01", "受注", LineBehavior.Normal),
            ("02", "値引き", LineBehavior.Discount),
            ("03", "サンプル", LineBehavior.Sample),
            ("04", "送料・手数料", LineBehavior.Fee),
            ("05", "諸口", LineBehavior.Misc),
        ];
        db.LineCategories.AddRange(categories.Select(c => new LineCategory
        {
            SlipKind = SlipKind.SalesOrder, Code = c.Code, Name = c.Name, Behavior = c.Behavior,
        }));
        await db.SaveChangesAsync(ct);
    }

    /// <summary>売上の区分を登録する。</summary>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>非同期の処理。</returns>
    private async Task SeedSalesCategoriesAsync(CancellationToken ct)
    {
        var existing = await db.LineCategories.Where(c => c.SlipKind == SlipKind.Sales).ToListAsync(ct);
        (string Code, string Name, LineBehavior Behavior)[] categories =
        [
            ("01", "売上", LineBehavior.Normal),
            ("02", "返品", LineBehavior.Return),
            ("03", "値引き", LineBehavior.Discount),
            ("04", "割戻し", LineBehavior.Rebate),
            ("05", "サンプル", LineBehavior.Sample),
            ("06", "送料・手数料", LineBehavior.Fee),
            ("07", "諸口", LineBehavior.Misc),
            ("08", "金額調整", LineBehavior.AmountAdjust),
            ("09", "消費税調整", LineBehavior.TaxAdjust),
        ];

        // 区分を登録済みのデータベースには、後から増えた調整の区分だけを足す。
        var missing = existing.Count == 0
            ? categories
            : categories.Where(c => c.Behavior.IsAdjustment()
                && existing.All(e => e.Code != c.Code && e.Behavior != c.Behavior)).ToArray();
        db.LineCategories.AddRange(missing.Select(c => new LineCategory
        {
            SlipKind = SlipKind.Sales, Code = c.Code, Name = c.Name, Behavior = c.Behavior,
        }));
        await db.SaveChangesAsync(ct);
    }

    /// <summary>入金の区分を登録する。</summary>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>非同期の処理。</returns>
    private async Task SeedReceiptCategoriesAsync(CancellationToken ct)
    {
        if (await db.LineCategories.AnyAsync(c => c.SlipKind == SlipKind.Receipt, ct))
        {
            // 既存のデータベースには、後から増えた区分（貸倒れ）だけを補う。
            if (!await db.LineCategories.AnyAsync(c => c.SlipKind == SlipKind.Receipt && c.Behavior == LineBehavior.BadDebt, ct))
            {
                var used = await db.LineCategories.Where(c => c.SlipKind == SlipKind.Receipt).Select(c => c.Code).ToListAsync(ct);
                var code = Enumerable.Range(0, 100).Select(i => i == 0 ? "12" : $"12-{i}").First(c => !used.Contains(c));
                db.LineCategories.Add(new LineCategory
                {
                    SlipKind = SlipKind.Receipt, Code = code, Name = "貸倒れ", Behavior = LineBehavior.BadDebt,
                });
                await db.SaveChangesAsync(ct);
            }

            return;
        }

        (string Code, string Name, LineBehavior Behavior)[] categories =
        [
            ("01", "振込", LineBehavior.BankTransfer),
            ("02", "現金", LineBehavior.Cash),
            ("03", "小切手", LineBehavior.Check),
            ("04", "手形", LineBehavior.PromissoryNote),
            ("05", "電子記録債権", LineBehavior.ElectronicRecord),
            ("06", "相殺", LineBehavior.Offset),
            ("07", "手数料", LineBehavior.BankFee),
            ("08", "値引き", LineBehavior.ReceiptDiscount),
            ("09", "売上割引", LineBehavior.CashDiscount),
            ("10", "入金差額（端数）", LineBehavior.Difference),
            ("11", "前受金充当", LineBehavior.AdvanceApplied),
            ("12", "貸倒れ", LineBehavior.BadDebt),
        ];
        db.LineCategories.AddRange(categories.Select(c => new LineCategory
        {
            SlipKind = SlipKind.Receipt, Code = c.Code, Name = c.Name, Behavior = c.Behavior,
        }));
        await db.SaveChangesAsync(ct);
    }

    /// <summary>祝日を登録する。</summary>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>非同期の処理。</returns>
    private async Task SeedHolidaysAsync(CancellationToken ct)
    {
        if (await db.Holidays.AnyAsync(ct))
        {
            return;
        }

        db.Holidays.AddRange(NationalHolidays.All.Select(h => new Holiday { Date = h.Date, Name = h.Name }));
        await db.SaveChangesAsync(ct);
    }

    /// <summary>単位を登録する。</summary>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>非同期の処理。</returns>
    private async Task SeedUnitsAsync(CancellationToken ct)
    {
        if (await db.Units.AnyAsync(ct))
        {
            return;
        }

        string[] names = ["個", "袋", "箱", "台", "本", "枚", "kg", "式", "ケース"];
        db.Units.AddRange(names.Select((name, i) => new UnitOfMeasure { Code = $"{i + 1:D2}", Name = name }));
        await db.SaveChangesAsync(ct);
    }

    /// <summary>サンプルの得意先と商品を登録する。</summary>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>非同期の処理。</returns>
    private async Task SeedSampleMastersAsync(CancellationToken ct)
    {
        if (!await db.Customers.AnyAsync(ct))
        {
            db.Customers.AddRange(
                new Customer { Code = "C0001", Name = "株式会社みなと食品（架空）", NameKana = "ミナトショクヒン", ClosingDayValues = [ClosingDay.EndOfMonthValue], PaymentMonthOffset = 1, PaymentDayValue = ClosingDay.EndOfMonthValue },
                new Customer { Code = "C0002", Name = "さくら物産株式会社（架空）", NameKana = "サクラブッサン", ClosingDayValues = [20], PaymentMonthOffset = 1, PaymentDayValue = 10 },
                new Customer { Code = "C0003", Name = "有限会社あおば商店（架空）", NameKana = "アオバショウテン", ClosingDayValues = [15], PaymentMonthOffset = 1, PaymentDayValue = 15, RevenueRecognitionBasis = RevenueRecognitionBasis.Acceptance });
        }

        if (!await db.Products.AnyAsync(ct))
        {
            var units = await db.Units.ToDictionaryAsync(u => u.Name, u => u.Id, ct);
            db.Products.AddRange(
                new Product { Code = "P-1001", Name = "業務用コーヒー豆 1kg", UnitId = units["袋"], UnitPrice = 2_400m, TaxCategory = TaxCategory.Reduced },
                new Product { Code = "P-1002", Name = "緑茶ティーバッグ 100包", UnitId = units["箱"], UnitPrice = 1_280m, TaxCategory = TaxCategory.Reduced },
                new Product { Code = "P-2001", Name = "紙コップ 7オンス 1000個", UnitId = units["箱"], UnitPrice = 3_150m, TaxCategory = TaxCategory.Standard },
                new Product { Code = "P-2002", Name = "コーヒーメーカー 業務用", UnitId = units["台"], UnitPrice = 48_000m, TaxCategory = TaxCategory.Standard },
                new Product { Code = "P-2003", Name = "ペーパーフィルター 500枚", UnitId = units["箱"], UnitPrice = 105m, TaxCategory = TaxCategory.Standard });
        }

        await db.SaveChangesAsync(ct);
        await SeedSampleProductUnitsAsync(ct);
        await SeedSampleBanksAsync(ct);
    }

    /// <summary>サンプルの銀行（支店）と、自社の口座（普通・当座）を登録する。口座番号は架空。</summary>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>非同期の処理。</returns>
    private async Task SeedSampleBanksAsync(CancellationToken ct)
    {
        if (await db.BankBranches.AnyAsync(ct))
        {
            return;
        }

        var branches = new[]
        {
            new BankBranch { BankCode = "0001", BankName = "みずほ銀行", BranchCode = "001", BranchName = "東京営業部" },
            new BankBranch { BankCode = "0005", BankName = "三菱UFJ銀行", BranchCode = "001", BranchName = "本店" },
            new BankBranch { BankCode = "0005", BankName = "三菱UFJ銀行", BranchCode = "310", BranchName = "新宿支店" },
            new BankBranch { BankCode = "0009", BankName = "三井住友銀行", BranchCode = "001", BranchName = "東京営業部" },
        };
        db.BankBranches.AddRange(branches);
        await db.SaveChangesAsync(ct);

        db.BankAccounts.AddRange(
            new BankAccount { Code = "B01", BankBranchId = branches[2].Id, DepositType = DepositType.Ordinary, AccountNumber = "1234567", HolderName = "株式会社サンプル商事" },
            new BankAccount { Code = "B02", BankBranchId = branches[3].Id, DepositType = DepositType.Current, AccountNumber = "7654321", HolderName = "株式会社サンプル商事" });
        await db.SaveChangesAsync(ct);
    }

    /// <summary>ケース売りのデモ。まだ販売単位を登録していない商品に、ケースを足す。</summary>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>非同期の処理。</returns>
    private async Task SeedSampleProductUnitsAsync(CancellationToken ct)
    {
        if (await db.ProductUnits.AnyAsync(ct))
        {
            return;
        }

        // 単位を登録済みのデータベースにも、デモに使う「ケース」を足す。コードは空いている番号にする。
        var caseUnit = await db.Units.Where(u => u.Name == "ケース").Select(u => (int?)u.Id).FirstOrDefaultAsync(ct);
        if (caseUnit is null)
        {
            var usedCodes = await db.Units.Select(u => u.Code).ToListAsync(ct);
            var number = Enumerable.Range(1, 99).First(n => !usedCodes.Contains($"{n:D2}"));
            var added = new UnitOfMeasure { Code = $"{number:D2}", Name = "ケース" };
            db.Units.Add(added);
            await db.SaveChangesAsync(ct);
            caseUnit = added.Id;
        }

        // 緑茶は12箱で1ケース（ケース単価は割引）、ペーパーフィルターは10箱で1ケース（単価は自動）。
        var specs = new (string Code, decimal Conversion, decimal? Price)[] { ("P-1002", 12m, 14_400m), ("P-2003", 10m, null) };
        foreach (var (code, conversion, price) in specs)
        {
            var productId = await db.Products.Where(p => p.Code == code).Select(p => (int?)p.Id).FirstOrDefaultAsync(ct);
            if (productId is not null)
            {
                db.ProductUnits.Add(new ProductUnit
                {
                    ProductId = productId.Value, UnitId = caseUnit.Value, ConversionQuantity = conversion, UnitPrice = price, DisplayOrder = 1,
                });
            }
        }

        await db.SaveChangesAsync(ct);
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "デモユーザーを作成しました: {UserName}（{Role}）")]
    private partial void LogUserCreated(string userName, string role);
}
