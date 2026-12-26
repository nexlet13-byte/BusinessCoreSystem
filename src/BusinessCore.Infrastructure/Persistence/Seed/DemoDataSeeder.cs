using BusinessCore.Application.Abstractions;
using BusinessCore.Application.Billing;
using BusinessCore.Application.Reports;
using BusinessCore.Application.Sales;
using BusinessCore.Domain.Billing;
using BusinessCore.Domain.Masters;
using BusinessCore.Domain.Tax;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace BusinessCore.Infrastructure.Persistence.Seed;

/// <summary>
/// デモ用の取引データ（受注 → 出荷・売上 → 入金 → 請求締め）。前々月から当日までの分を作る（設定により、その前の2年分の履歴も作る）。
/// 画面と同じユースケースを通すので、仕訳や請求残高は実際の操作と同じ結果になる。
/// 受注が1件でもあれば何もしない（入力済みのデータは変えない）。
/// </summary>
public sealed partial class DemoDataSeeder(IServiceScopeFactory scopes, TimeProvider timeProvider, ILogger<DemoDataSeeder> logger)
{
    /// <summary>既存の取引を作り始める月（今月の何か月前か。前々月から）。履歴はこの前の月までを作る。</summary>
    private const int TransactionsStartMonthsAgo = 2;

    private static readonly string[] RequiredUnits = ["箱", "本"];

    private readonly Dictionary<string, int> _customers = [];
    private readonly Dictionary<string, (int Id, decimal Price)> _products = [];
    private readonly Dictionary<string, int> _employees = [];

    /// <summary>デモ用の取引データを作る。</summary>
    /// <param name="includeHistory">過去2年分の履歴（前年同期比などの確認用）も作るか。作るのは、取引がまだない DB だけ（受注・売上・入金・請求書・開始残高のどれかがあれば作らない）。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>非同期の処理。</returns>
    public async Task SeedAsync(bool includeHistory = false, CancellationToken ct = default)
    {
        if (await DbAsync(db => db.SalesOrders.AnyAsync(ct))
            || !await DbAsync(db => db.Customers.AnyAsync(c => c.Code == "C0001", ct)))
        {
            LogSkipped();
            return;
        }

        // 今日の日付は1回だけ取り、履歴と今の取引で同じ日付を使う（処理中に日付が変わっても、月が抜けたり重なったりしない）。
        var today = timeProvider.Today();
        await SeedMastersAsync(ct);
        if (includeHistory)
        {
            if (await HasOtherTransactionsAsync(ct))
            {
                // 履歴を後から足すと、過去の売上が次の請求締めに混ざるので足さない。
                LogHistorySkipped();
            }
            else
            {
                // 履歴は、請求締めが日付の順になるように、今の取引より先に作る。
                await SeedHistoryAsync(today, ct);
            }
        }

        await SeedTransactionsAsync(today, ct);
        LogSeeded();
    }

    /// <summary>デモ用のマスタを用意する。</summary>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>非同期の処理。</returns>
    private async Task SeedMastersAsync(CancellationToken ct)
    {
        await DbAsync(async db =>
        {
            // 単位マスタは、商品の単位から移行した場合など、必要な単位がそろっていないことがある。
            var unitCodes = await db.Units.Select(u => u.Code).ToListAsync(ct);
            var next = 1;
            foreach (var name in RequiredUnits)
            {
                if (await db.Units.AnyAsync(u => u.Name == name, ct))
                {
                    continue;
                }

                while (unitCodes.Contains($"{next:D2}"))
                {
                    next++;
                }

                unitCodes.Add($"{next:D2}");
                db.Units.Add(new UnitOfMeasure { Code = $"{next:D2}", Name = name });
            }

            await db.SaveChangesAsync(ct);
            var units = (await db.Units.ToListAsync(ct)).GroupBy(u => u.Name).ToDictionary(g => g.Key, g => g.First().Id);
            Product[] products =
            [
                new() { Code = "P-1003", Name = "ドリップバッグ 50袋", UnitId = units["箱"], UnitPrice = 3_600m, TaxCategory = TaxCategory.Reduced },
                new() { Code = "P-3001", Name = "業務用洗剤 5L", UnitId = units["本"], UnitPrice = 1_980m, TaxCategory = TaxCategory.Standard },
                new() { Code = "P-3002", Name = "紙ナプキン 5000枚", UnitId = units["箱"], UnitPrice = 2_450m, TaxCategory = TaxCategory.Standard },
            ];
            var existingProducts = await db.Products.Select(p => p.Code).ToListAsync(ct);
            db.Products.AddRange(products.Where(p => !existingProducts.Contains(p.Code)));

            var head = await db.Customers.SingleAsync(c => c.Code == "C0001", ct);
            Customer[] customers =
            [
                new() { Code = "C0004", Name = "株式会社みなと食品 横浜支店（架空）", NameKana = "ミナトショクヒンヨコハマ", BillingCustomerId = head.Id },
                new() { Code = "C0005", Name = "ひので珈琲店（架空）", NameKana = "ヒノデコーヒー", ClosingType = ClosingType.PerTransaction, ClosingDayValues = [], PaymentTerm = PaymentTermType.DaysAfterClosing, PaymentDaysAfter = 10 },
                new() { Code = "C0006", Name = "つばき商事株式会社（架空）", NameKana = "ツバキショウジ", ClosingDayValues = [10, 20, ClosingDay.EndOfMonthValue] },
                new() { Code = "C0007", Name = "かえで食堂（架空）", NameKana = "カエデショクドウ", TaxCalculationUnit = TaxCalculationUnit.Slip },
                new() { Code = "C0008", Name = "みどり青果店（架空）", NameKana = "ミドリセイカテン", SettlementType = SettlementType.Cash },
                new() { Code = "C0009", Name = "あさひ貿易株式会社（架空）", NameKana = "アサヒボウエキ", IsExportTrade = true },
            ];
            var existingCustomers = await db.Customers.Select(c => c.Code).ToListAsync(ct);
            db.Customers.AddRange(customers.Where(c => !existingCustomers.Contains(c.Code)));

            if (!await db.Employees.AnyAsync(e => e.Code == "E004", ct))
            {
                var sales = await db.Departments.FirstOrDefaultAsync(d => d.Code == "100", ct);
                db.Employees.Add(new Employee { Code = "E004", Name = "営業 次郎", DepartmentId = sales?.Id });
            }

            await db.SaveChangesAsync(ct);

            if (!await db.DeliveryDestinations.AnyAsync(ct))
            {
                var second = await db.Customers.SingleAsync(c => c.Code == "C0002", ct);
                db.DeliveryDestinations.AddRange(
                    new DeliveryDestination { CustomerId = head.Id, Code = "D01", Name = "第一倉庫", PostalCode = "100-0002", Address = "架空県みなと市倉庫町1-1" },
                    new DeliveryDestination { CustomerId = head.Id, Code = "D02", Name = "川崎物流センター", Address = "架空県川崎市流通2-2" },
                    new DeliveryDestination { CustomerId = second.Id, Code = "D01", Name = "本社ショールーム", Address = "架空県さくら市本町3-3" });
                await db.SaveChangesAsync(ct);
            }

            if (!await db.Warehouses.AnyAsync(ct))
            {
                db.Warehouses.AddRange(
                    new Warehouse { Code = "W01", Name = "本社倉庫（架空）" },
                    new Warehouse { Code = "W02", Name = "第二倉庫（架空）" });
                await db.SaveChangesAsync(ct);
                var profile = await db.CompanyProfiles.OrderBy(c => c.Id).FirstOrDefaultAsync(ct);
                if (profile is not null && profile.DefaultWarehouseId is null)
                {
                    profile.DefaultWarehouseId = await db.Warehouses.Where(w => w.Code == "W01").Select(w => w.Id).SingleAsync(ct);
                }
            }

            if (!await db.Suppliers.AnyAsync(ct))
            {
                db.Suppliers.AddRange(
                    new Supplier { Code = "S0001", Name = "みなと珈琲商事株式会社（架空）", NameKana = "ミナトコーヒーショウジ", ClosingDayValue = ClosingDay.EndOfMonthValue, PaymentMonthOffset = 1, PaymentDayValue = ClosingDay.EndOfMonthValue },
                    new Supplier { Code = "S0002", Name = "さくら紙器株式会社（架空）", NameKana = "サクラシキ", ClosingDayValue = 20, PaymentMonthOffset = 1, PaymentDayValue = 10 },
                    new Supplier { Code = "S0003", Name = "あおば機器販売（架空）", NameKana = "アオバキキハンバイ", ClosingDayValue = 25, PaymentMonthOffset = 2, PaymentDayValue = ClosingDay.EndOfMonthValue, TaxRounding = RoundingMode.HalfUp });
                await db.SaveChangesAsync(ct);
            }

            // 担当者別の帳票を確かめられるように、得意先の営業担当者をコード順に2人へ振り分ける。
            var staffIds = await db.Employees.Where(e => e.Code == "E002" || e.Code == "E004")
                .OrderBy(e => e.Code).Select(e => e.Id).ToListAsync(ct);
            var allCustomers = await db.Customers.OrderBy(c => c.Code).ToListAsync(ct);
            for (var i = 0; i < allCustomers.Count && staffIds.Count > 0; i++)
            {
                allCustomers[i].StaffEmployeeId ??= staffIds[i % staffIds.Count];
            }

            await db.SaveChangesAsync(ct);
            foreach (var c in allCustomers)
            {
                _customers[c.Code] = c.Id;
            }

            foreach (var p in await db.Products.ToListAsync(ct))
            {
                _products[p.Code] = (p.Id, p.UnitPrice);
            }

            foreach (var e in await db.Employees.ToListAsync(ct))
            {
                _employees[e.Code] = e.Id;
            }

            return true;
        });
    }

    /// <summary>受注以外の取引（売上・入金・請求書・開始残高）が1件でもあるか。</summary>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>1件でもあれば true。</returns>
    private Task<bool> HasOtherTransactionsAsync(CancellationToken ct)
        => DbAsync(async db => await db.SalesSlips.AnyAsync(ct)
            || await db.Receipts.AnyAsync(ct)
            || await db.Invoices.AnyAsync(ct)
            || await db.OpeningBalances.AnyAsync(ct));

    /// <summary>その月の指定した日（その月にない日は月末）。</summary>
    /// <param name="month">月（その月の1日）。</param>
    /// <param name="day">日。</param>
    /// <returns>日付。</returns>
    private static DateOnly MonthDay(DateOnly month, int day)
        => new(month.Year, month.Month, Math.Min(day, DateTime.DaysInMonth(month.Year, month.Month)));

    /// <summary>受注から請求締めまでの取引を作る。</summary>
    /// <param name="today">今日の日付（この日より先の日付は作らない）。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>非同期の処理。</returns>
    private async Task SeedTransactionsAsync(DateOnly today, CancellationToken ct)
    {
        var thisMonth = new DateOnly(today.Year, today.Month, 1);
        var lastMonth = thisMonth.AddMonths(-1);
        var twoMonthsAgo = thisMonth.AddMonths(-TransactionsStartMonthsAgo);

        // 当日より先の日付は作らない。
        DateOnly Day(DateOnly month, int day)
        {
            var date = MonthDay(month, day);
            return date > today ? today : date;
        }

        // 前々月の売上と締め
        await SellAsync("C0001", Day(twoMonthsAgo, 3), ct, ("P-1001", 10), ("P-2001", 4));
        await SellAsync("C0002", Day(twoMonthsAgo, 8), ct, ("P-2002", 2), ("P-2003", 10));
        await SellAsync("C0004", Day(twoMonthsAgo, 12), ct, ("P-1002", 20));
        await SellAsync("C0007", Day(twoMonthsAgo, 18), ct, ("P-1003", 5), ("P-3001", 6));
        await CloseAsync(Day(twoMonthsAgo, 20), ct, "C0002");
        await CloseAsync(Day(twoMonthsAgo, 31), ct, "C0001", "C0007");

        // 前月：入金、分割出荷、検収基準、都度締め、赤伝
        await ReceiveAsync("C0002", Day(lastMonth, 10), LineBehavior.ElectronicRecord, 1.0m, 0, ct);
        var split = await OrderAsync("C0001", Day(lastMonth, 4), "D01", ct, ("P-1001", 15), ("P-2003", 20));
        await ShipAsync(split, Day(lastMonth, 6), ct, 8, 20);
        await SellAsync("C0006", Day(lastMonth, 7), ct, ("P-3002", 12));
        await CloseAsync(Day(lastMonth, 10), ct, "C0006");
        await SellAsync("C0002", Day(lastMonth, 11), ct, ("P-2001", 8));
        var acceptance = await OrderAsync("C0003", Day(lastMonth, 14), null, ct, ("P-2002", 1), ("P-1001", 3));
        var accepted = await ShipAsync(acceptance, Day(lastMonth, 16), ct, 1, 3);
        await SellAsync("C0005", Day(lastMonth, 17), ct, ("P-1003", 8));
        await CloseAsync(Day(lastMonth, 18), ct, "C0005");
        await ShipAsync(split, Day(lastMonth, 19), ct, 7, 0);
        await CloseAsync(Day(lastMonth, 20), ct, "C0002");
        var wrong = await SellAsync("C0007", Day(lastMonth, 22), ct, ("P-3001", 10));
        await RunAsync<SalesSlipService, int>(s => s.ReverseAsync(wrong, Day(lastMonth, 23), string.Empty, ct));
        await SellAsync("C0007", Day(lastMonth, 23), ct, ("P-3001", 1), ("P-3002", 2));
        // 現金の得意先（売上と同時に現金の入金が自動で登録され、請求書は作らない）。
        await SellAsync("C0008", Day(lastMonth, 25), ct, ("P-1003", 3));
        await RunAsync<SalesSlipService, bool>(async s =>
        {
            await s.AcceptAsync(accepted, Day(lastMonth, 24), string.Empty, ct);
            return true;
        });
        await ReceiveAsync("C0001", Day(lastMonth, 28), LineBehavior.BankTransfer, 1.0m, 440, ct);
        await ReceiveAsync("C0007", Day(lastMonth, 28), LineBehavior.Cash, 0.5m, 0, ct);
        // 輸出免税の取引の得意先（商品は標準・軽減の区分のまま、売上の行が輸出免税になり、消費税が0円の売上と請求書になる）。
        await SellAsync("C0009", Day(lastMonth, 26), ct, ("P-1001", 6), ("P-2001", 2));
        await CloseAsync(Day(lastMonth, 31), ct, "C0001", "C0007", "C0009");

        // 当月：まだ締めていない取引と、受注残・未検収・取消
        await ReceiveAsync("C0005", Day(thisMonth, 2), LineBehavior.Cash, 1.0m, 0, ct);
        var backorder = await OrderAsync("C0001", Day(thisMonth, 3), "D01", ct, ("P-1001", 20), ("P-2001", 10));
        await ShipAsync(backorder, Day(thisMonth, 5), ct, 12, 10);
        await ReceiveAsync("C0002", Day(thisMonth, 10), LineBehavior.BankTransfer, 1.0m, 440, ct, "B02");
        await SellAsync("C0002", Day(thisMonth, 12), ct, ("P-2003", 30), ("P-1002", 12));
        await CloseAsync(Day(thisMonth, 15), ct, "C0003");
        await SellAsync("C0004", Day(thisMonth, 18), ct, ("P-1003", 6), ("P-3002", 3));
        var waiting = await OrderAsync("C0003", Day(thisMonth, 20), null, ct, ("P-1001", 5));
        await ShipAsync(waiting, Day(thisMonth, 22), ct, 5);
        await ReceiveAsync("C0001", Day(thisMonth, 25), LineBehavior.PromissoryNote, 0.6m, 0, ct);
        await OrderAsync("C0006", Day(thisMonth, 24), null, ct, ("P-3001", 24), ("P-3002", 10));
        await OrderAsync("C0001", Day(thisMonth, 26), "D02", ct, ("P-2002", 3));
        // 受注を通さない直接売上（返品を含む）
        var directSaleId = await RunAsync<DirectSaleService, int>(async s =>
        {
            var categories = await s.LineCategoriesAsync(ct);
            return await s.CreateDirectAsync(
                new DirectSaleInput
                {
                    CustomerId = _customers["C0007"],
                    SalesDate = Day(thisMonth, 7),
                    Note = "店頭で販売",
                    Lines =
                    [
                        new SalesOrderLineInput { ProductId = _products["P-1002"].Id, Quantity = 4, UnitPrice = _products["P-1002"].Price },
                        new SalesOrderLineInput
                        {
                            LineCategoryId = categories.First(c => c.Behavior == LineBehavior.Return).Id,
                            ProductId = _products["P-1002"].Id, Quantity = 1, UnitPrice = _products["P-1002"].Price,
                        },
                    ],
                },
                ct);
        });
        // バッチ（ログインユーザーなし）で作った直接売上には担当と部署が入らないので、デモの営業担当者を設定する。
        // 納品書に印字する内容は登録の時点で保存されているので、担当者を入れた後で作り直す。
        await using (var scope = scopes.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<BusinessCoreDbContext>();
            var staff = await db.Employees.SingleAsync(e => e.Code == "E002", ct);
            await db.SalesSlips.Where(s => s.Id == directSaleId).ExecuteUpdateAsync(
                u => u.SetProperty(s => s.StaffEmployeeId, staff.Id).SetProperty(s => s.DepartmentId, staff.DepartmentId), ct);
            var slip = await db.SalesSlips.Include(s => s.Lines).SingleAsync(s => s.Id == directSaleId, ct);
            var print = await scope.ServiceProvider.GetRequiredService<PrintSnapshotFactory>().ForSlipAsync(slip, ct);
            slip.RecordPrintSnapshot(print?.ToJson());
            await db.SaveChangesAsync(ct);
        }

        var lost = await OrderAsync("C0006", Day(thisMonth, 8), null, ct, ("P-2001", 6));
        await RunAsync<SalesOrderService, bool>(async s =>
        {
            await s.SetLostAsync(lost, 1, restore: false, string.Empty, ct);
            return true;
        });
        var cancelled = await OrderAsync("C0007", Day(thisMonth, 25), null, ct, ("P-1002", 5));
        await RunAsync<SalesOrderService, bool>(async s =>
        {
            await s.CancelAsync(cancelled, string.Empty, ct);
            return true;
        });
    }

    /// <summary>受注を登録する。</summary>
    /// <param name="customer">得意先コード。</param>
    /// <param name="date">受注日。</param>
    /// <param name="destinationCode">納入先コード（なければ null）。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <param name="lines">商品コードと数量。</param>
    /// <returns>受注の Id。</returns>
    private Task<int> OrderAsync(
        string customer, DateOnly date, string? destinationCode, CancellationToken ct, params (string Code, int Quantity)[] lines)
        => RunAsync<SalesOrderService, int>(async service =>
        {
            var customerId = _customers[customer];
            var destinationId = destinationCode is null
                ? null
                : await DbAsync(db => db.DeliveryDestinations
                    .Where(d => d.CustomerId == customerId && d.Code == destinationCode)
                    .Select(d => (int?)d.Id)
                    .FirstOrDefaultAsync(ct));
            return await service.CreateAsync(
                new SalesOrderInput
                {
                    CustomerId = customerId,
                    OrderDate = date,
                    RequestedDeliveryDate = date.AddDays(3),
                    StaffEmployeeId = _employees.GetValueOrDefault("E002") is var staff and > 0 ? staff : null,
                    DeliveryDestinationId = destinationId,
                    Lines = lines
                        .Select(l => new SalesOrderLineInput
                        {
                            ProductId = _products[l.Code].Id, Quantity = l.Quantity, UnitPrice = _products[l.Code].Price,
                        })
                        .ToList(),
                },
                ct);
        });

    /// <summary>受注の行の順に数量を指定して出荷する。</summary>
    /// <param name="orderId">受注の Id。</param>
    /// <param name="date">出荷日。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <param name="quantities">受注の行ごとの出荷数量。</param>
    /// <returns>出荷・売上伝票の Id。</returns>
    private Task<int> ShipAsync(int orderId, DateOnly date, CancellationToken ct, params int[] quantities)
        => RunAsync<ShipmentService, int>(service => service.CreateAsync(
            new SalesSlipInput
            {
                OrderId = orderId,
                ShipmentDate = date,
                Lines = quantities.Select((q, i) => new ShipLineInput { OrderLineNo = i + 1, Quantity = q }).ToList(),
            },
            ct));

    /// <summary>受注して全量を出荷する。戻り値は出荷・売上伝票の Id。</summary>
    /// <param name="customer">得意先コード。</param>
    /// <param name="date">受注日と出荷日。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <param name="lines">商品コードと数量。</param>
    /// <returns>出荷・売上伝票の Id。</returns>
    private async Task<int> SellAsync(string customer, DateOnly date, CancellationToken ct, params (string Code, int Quantity)[] lines)
    {
        var orderId = await OrderAsync(customer, date, null, ct, lines);
        return await ShipAsync(orderId, date, ct, lines.Select(l => l.Quantity).ToArray());
    }

    /// <summary>請求締めを実行する。</summary>
    /// <param name="date">締日。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <param name="customers">締める得意先コード。</param>
    /// <returns>作成した請求書の件数。</returns>
    private Task<int> CloseAsync(DateOnly date, CancellationToken ct, params string[] customers)
        => RunAsync<ClosingService, int>(async service =>
        {
            var ids = customers.Select(c => _customers[c]).ToList();
            return (await service.CloseAsync(date, ids, ct)).Count;
        });

    /// <summary>直近の請求額の <paramref name="ratio"/> 倍を入金する。手数料はその中から差し引く。</summary>
    /// <param name="customer">得意先コード。</param>
    /// <param name="date">入金日。</param>
    /// <param name="method">入金の方法。</param>
    /// <param name="ratio">直近の請求額に対する入金の割合。</param>
    /// <param name="fee">手数料。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <param name="bankAccountCode">振込先の口座コード（振込のときだけ使う）。</param>
    /// <returns>非同期の処理。</returns>
    private async Task ReceiveAsync(
        string customer, DateOnly date, LineBehavior method, decimal ratio, decimal fee, CancellationToken ct, string bankAccountCode = "B01")
    {
        var customerId = _customers[customer];
        var billed = await DbAsync(async db =>
        {
            var last = await db.Invoices.AsNoTracking()
                .Where(i => i.CustomerId == customerId && i.Status == InvoiceStatus.Issued)
                .OrderByDescending(i => i.ClosingDate).ThenByDescending(i => i.InvoiceNumber)
                .FirstOrDefaultAsync(ct);
            return last?.BilledAmount ?? 0;
        });
        var bankAccountId = method == LineBehavior.BankTransfer
            ? await DbAsync(db => db.BankAccounts.AsNoTracking().Where(a => a.Code == bankAccountCode).Select(a => a.Id).SingleAsync(ct))
            : (int?)null;
        var total = decimal.Truncate(billed * ratio);
        if (total <= fee)
        {
            return;
        }

        await RunAsync<ReceiptService, int>(async service =>
        {
            var categories = await service.CategoriesAsync(ct);
            ReceiptLineInput Line(LineBehavior behavior, decimal amount)
                => new()
                {
                    LineCategoryId = categories.First(c => c.Behavior == behavior).Id, Amount = amount,
                    BankAccountId = behavior == LineBehavior.BankTransfer ? bankAccountId : null,
                };

            List<ReceiptLineInput> lines = [Line(method, total - fee)];
            if (fee > 0)
            {
                lines.Add(Line(LineBehavior.BankFee, fee));
            }

            return await service.CreateAsync(new ReceiptInput { CustomerId = customerId, ReceiptDate = date, Lines = lines }, ct);
        });
    }

    // 画面の1回の操作と同じように、操作ごとに新しいスコープ（DbContext）を使う。
    /// <summary>新しいスコープでサービスを取り出して処理する。</summary>
    /// <typeparam name="TService">サービスの型。</typeparam>
    /// <typeparam name="TResult">結果の型。</typeparam>
    /// <param name="action">実行する処理。</param>
    /// <returns>処理の結果。</returns>
    private async Task<TResult> RunAsync<TService, TResult>(Func<TService, Task<TResult>> action)
        where TService : notnull
    {
        await using var scope = scopes.CreateAsyncScope();
        return await action(scope.ServiceProvider.GetRequiredService<TService>());
    }

    /// <summary>新しいスコープのデータベースで処理する。</summary>
    /// <typeparam name="TResult">結果の型。</typeparam>
    /// <param name="action">実行する処理。</param>
    /// <returns>処理の結果。</returns>
    private Task<TResult> DbAsync<TResult>(Func<BusinessCoreDbContext, Task<TResult>> action)
        => RunAsync(action);

    [LoggerMessage(Level = LogLevel.Information, Message = "デモ用の取引データを作成しました。")]
    private partial void LogSeeded();

    [LoggerMessage(Level = LogLevel.Information, Message = "すでに受注があるので、デモ用の取引データは作成しません（履歴が欲しいときは DB を作り直してください）。")]
    private partial void LogSkipped();

    [LoggerMessage(Level = LogLevel.Information, Message = "すでに売上・入金・請求書・開始残高があるので、デモ用の履歴は作成しません。")]
    private partial void LogHistorySkipped();
}
