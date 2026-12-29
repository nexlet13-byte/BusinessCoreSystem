using BusinessCore.Application.Abstractions;
using BusinessCore.Application.Common;
using BusinessCore.Application.Inventory;
using BusinessCore.Application.Masters.Products;
using BusinessCore.Application.Sales;
using BusinessCore.Domain.Accounting;
using BusinessCore.Domain.Common;
using BusinessCore.Domain.Inventory;
using BusinessCore.Domain.Masters;
using BusinessCore.Domain.Sales;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace BusinessCore.IntegrationTests;

/// <summary>
/// 出荷での在庫の払出と売上原価（売上原価対立法）：払出の原価、売上原価の別仕訳、検収待ち、出荷取消・赤伝・訂正での戻し、
/// 在庫不足、同時出荷、商品の区分変更の制限、画面。
/// </summary>
public class ShipmentInventoryTests(BusinessCoreWebFactory factory) : IntegrationTestBase(factory), IClassFixture<BusinessCoreWebFactory>
{
    private DateOnly Today => Factory.Services.GetRequiredService<TimeProvider>().Today();

    /// <summary>テスト用の得意先・商品・倉庫と、開始在庫。</summary>
    private sealed record Setup(int Customer, int Product, int Warehouse, string ProductCode);

    /// <summary>得意先（掛け）・在庫管理の商品・倉庫を作り、開始在庫（数量と評価額）を登録する。</summary>
    private async Task<Setup> SetupAsync(decimal quantity, decimal amount, RevenueRecognitionBasis basis = RevenueRecognitionBasis.Shipment)
    {
        var suffix = Guid.NewGuid().ToString("N")[..6];
        var customer = await DbAsync(async db =>
        {
            var c = new Customer { Code = $"T-SC{suffix}", Name = "出荷原価のテスト", ClosingDayValues = [20], RevenueRecognitionBasis = basis };
            db.Add(c);
            await db.SaveChangesAsync();
            return c.Id;
        });
        var code = $"T-SP{suffix}";
        var product = await StockProductIdAsync(code);
        var warehouse = await WarehouseIdAsync($"T-SW{suffix}");
        await OpenAsync(warehouse, product, quantity, amount);
        return new Setup(customer, product, warehouse, code);
    }

    /// <summary>開始在庫を登録する（在庫と評価額を足す）。</summary>
    private Task<int> OpenAsync(int warehouse, int product, decimal quantity, decimal amount)
        => WithAsync(sp => sp.GetRequiredService<InventoryOpeningService>().CreateAsync(new InventoryOpeningInput
        {
            SubmissionToken = Guid.NewGuid(), WarehouseId = warehouse, OpeningDate = Today, Note = "出荷のテスト",
            Lines = [new InventoryOpeningLineInput { ProductId = product, Quantity = quantity, Amount = amount }],
        }));

    /// <summary>入荷（発注なし）で、在庫を足す。単価を変えると、在庫の平均単価が変わる。</summary>
    private async Task ReceiveAsync(Setup s, decimal quantity, decimal price)
    {
        var supplier = await SupplierIdAsync("T-SHIP-SUP");
        await WithAsync(sp => sp.GetRequiredService<BusinessCore.Application.Purchasing.ReceivingService>().CreateAsync(new BusinessCore.Application.Purchasing.ReceivingInput
        {
            SubmissionToken = Guid.NewGuid(), SupplierId = supplier, WarehouseId = s.Warehouse, ReceivingDate = Today,
            Lines = [new BusinessCore.Application.Purchasing.ReceivingLineInput { ProductId = s.Product, Quantity = quantity, UnitPrice = price }],
        }));
    }

    /// <summary>受注を登録する（数量を、単価300円で）。</summary>
    private Task<int> OrderAsync(Setup s, decimal quantity, decimal price = 300, int daysAgo = 0)
        => WithAsync(sp => sp.GetRequiredService<SalesOrderService>().CreateAsync(new SalesOrderInput
        {
            CustomerId = s.Customer, OrderDate = Today.AddDays(-daysAgo),
            Lines = [new SalesOrderLineInput { ProductId = s.Product, Quantity = quantity, UnitPrice = price }],
        }));

    /// <summary>受注を出荷する（数量を指定しなければ受注残の全部。倉庫の指定が null なら、画面の既定のまま）。</summary>
    private Task<int> ShipAsync(int order, int? warehouse, decimal? quantity = null, Guid? token = null, DateOnly? issueDate = null)
        => WithAsync(async sp =>
        {
            var shipments = sp.GetRequiredService<ShipmentService>();
            var (_, input) = await shipments.PrepareAsync(order);
            input.WarehouseId = warehouse;
            input.SubmissionToken = token;
            if (issueDate is not null)
            {
                input.IssueDate = issueDate;
            }

            if (quantity is { } q)
            {
                input.Lines[0].Quantity = q;
            }

            return await shipments.CreateAsync(input);
        });

    private Task<SalesSlip> SlipAsync(int id)
        => DbAsync(db => db.SalesSlips.AsNoTracking().Include(s => s.Lines).SingleAsync(s => s.Id == id));

    private async Task<string> RowVersionAsync(int id)
        => Convert.ToBase64String(await DbAsync(db => db.SalesSlips.Where(s => s.Id == id).Select(s => s.RowVersion).SingleAsync()));

    private Task<InventoryBalance?> BalanceAsync(Setup s)
        => DbAsync(db => db.InventoryBalances.AsNoTracking().SingleOrDefaultAsync(b => b.ProductId == s.Product && b.WarehouseId == s.Warehouse));

    /// <summary>在庫（数量・評価額）。</summary>
    private async Task<(decimal Quantity, decimal Amount)> StockAsync(Setup s)
    {
        var b = await BalanceAsync(s);
        return (b?.Quantity ?? 0, b?.Amount ?? 0);
    }

    private Task<List<(string Code, decimal Debit, decimal Credit)>> JournalAsync(int? journalId)
        => DbAsync(async db => (await (
            from l in db.JournalEntries.Where(j => j.Id == journalId).SelectMany(j => j.Lines)
            join a in db.Accounts on l.AccountId equals a.Id
            orderby a.Code
            select new { a.Code, l.Debit, l.Credit }).ToListAsync()).Select(x => (x.Code, x.Debit, x.Credit)).ToList());

    private Task<List<InventoryMovement>> MovementsAsync(Setup s)
        => DbAsync(db => db.InventoryMovements.AsNoTracking().Where(m => m.ProductId == s.Product).OrderBy(m => m.Id).ToListAsync());

    [Fact]
    public async Task 出荷すると在庫を払い出して原価が決まり_売上原価の仕訳が売上の仕訳とは別に作られる()
    {
        var s = await SetupAsync(10, 1_050);
        var order = await OrderAsync(s, 4);
        var slipId = await ShipAsync(order, s.Warehouse);
        var slip = await SlipAsync(slipId);

        // 在庫：10個・1,050円から4個を払い出す（1,050 × 4 ÷ 10 = 420円）。
        Assert.Equal((6m, 630m), await StockAsync(s));
        var line = Assert.Single(slip.Lines);
        Assert.Equal((420m, SalesLineCostKind.StockIssue), (line.CostAmount, line.CostKind));
        Assert.Equal(s.Warehouse, slip.WarehouseId);

        // 売上の仕訳（売掛金・売上・仮受消費税）と、売上原価の仕訳（売上原価／商品）は、別の仕訳。
        Assert.NotNull(slip.JournalEntryId);
        Assert.NotNull(slip.CostJournalEntryId);
        Assert.NotEqual(slip.JournalEntryId, slip.CostJournalEntryId);
        Assert.Equal([(SystemAccountCodes.Merchandise, 0m, 420m), (SystemAccountCodes.CostOfSales, 420m, 0m)], await JournalAsync(slip.CostJournalEntryId));
        Assert.Equal(3, (await JournalAsync(slip.JournalEntryId)).Count);
        var entry = await DbAsync(db => db.JournalEntries.AsNoTracking().SingleAsync(j => j.Id == slip.CostJournalEntryId));
        Assert.Equal((JournalSourceType.SalesCost, slip.SalesDate), (entry.SourceType, entry.EntryDate));

        // 受払：出荷の行が、元の伝票の番号と行番号で残る。
        var movement = (await MovementsAsync(s)).Last();
        Assert.Equal((InventoryMovementKind.Shipment, -4m, -420m, slip.SlipNumber, 1), (movement.Kind, movement.Quantity, movement.Amount, movement.DocumentNumber, movement.LineNo));
    }

    [Fact]
    public async Task 全量を払い出すと評価額が残らず_在庫が足りないと断って何も変わらない()
    {
        var s = await SetupAsync(3, 1_000);
        var order = await OrderAsync(s, 5);

        // 3個しかないのに5個の出荷。伝票も受注残の更新も、在庫の変化もない。
        var ex = await Assert.ThrowsAsync<DomainException>(() => ShipAsync(order, s.Warehouse));
        Assert.Contains("在庫", ex.Message, StringComparison.Ordinal);
        Assert.Equal((3m, 1_000m), await StockAsync(s));
        Assert.Equal(0, await DbAsync(db => db.SalesSlips.CountAsync(x => x.SalesOrderId == order)));
        Assert.Equal(0m, await DbAsync(db => db.SalesOrders.Where(o => o.Id == order).SelectMany(o => o.Lines).Select(l => l.ShippedQuantity).SingleAsync()));

        // 残りを全部出す：評価額は、端数も含めてそのまま全額が出る（1,000円を3個で、333円ずつにしない）。
        var slip = await SlipAsync(await ShipAsync(order, s.Warehouse, 3));
        Assert.Equal(1_000m, slip.Lines.Single().CostAmount);
        Assert.Equal((0m, 0m), await StockAsync(s));
    }

    [Fact]
    public async Task 会社の既定の倉庫は画面の初期値になり_空のまま送られたときは補わずに断る()
    {
        var s = await SetupAsync(10, 1_000);
        var before = await DbAsync(db => db.CompanyProfiles.OrderBy(p => p.Id).Select(p => p.DefaultWarehouseId).FirstOrDefaultAsync());
        try
        {
            await SetDefaultWarehouseAsync(s.Warehouse);
            var order = await OrderAsync(s, 1);
            var (_, input) = await WithAsync(sp => sp.GetRequiredService<ShipmentService>().PrepareAsync(order));
            Assert.Equal(s.Warehouse, input.WarehouseId);

            // 既定の倉庫があっても、空で送られたら、黙って既定の倉庫から出さない。
            var ex = await Assert.ThrowsAsync<DomainException>(() => ShipAsync(order, null));
            Assert.Contains("出荷元の倉庫", ex.Message, StringComparison.Ordinal);
            Assert.Equal((10m, 1_000m), await StockAsync(s));
        }
        finally
        {
            await SetDefaultWarehouseAsync(before);
        }
    }

    private Task<int> SetDefaultWarehouseAsync(int? warehouse)
        => DbAsync(async db =>
        {
            var profile = await db.CompanyProfiles.OrderBy(p => p.Id).FirstOrDefaultAsync();
            if (profile is null)
            {
                return 0;
            }

            profile.DefaultWarehouseId = warehouse;
            return await db.SaveChangesAsync();
        });

    [Fact]
    public async Task 出荷元の倉庫は使える倉庫だけ()
    {
        var s = await SetupAsync(10, 1_000);
        var order = await OrderAsync(s, 1);
        await DbAsync(async db =>
        {
            (await db.Warehouses.SingleAsync(w => w.Id == s.Warehouse)).IsActive = false;
            return await db.SaveChangesAsync();
        });

        await Assert.ThrowsAsync<DomainException>(() => ShipAsync(order, s.Warehouse));
        await Assert.ThrowsAsync<DomainException>(() => ShipAsync(order, 999_999));
        Assert.Equal((10m, 1_000m), await StockAsync(s));
    }

    [Fact]
    public async Task 検収基準は出荷で在庫から出て_売上原価は検収で計上され_その間は検収待ちの原価として照合に出る()
    {
        var s = await SetupAsync(10, 1_050, RevenueRecognitionBasis.Acceptance);
        var before = await WithAsync(sp => sp.GetRequiredService<IInventoryMaintenance>().CheckAsync());
        var slipId = await ShipAsync(await OrderAsync(s, 4), s.Warehouse);
        var slip = await SlipAsync(slipId);

        // 出荷の時点で在庫から出るが、売上も売上原価の仕訳もまだない。
        Assert.Equal(SalesSlipStatus.AwaitingAcceptance, slip.Status);
        Assert.Equal((6m, 630m), await StockAsync(s));
        Assert.Null(slip.CostJournalEntryId);
        var during = await WithAsync(sp => sp.GetRequiredService<IInventoryMaintenance>().CheckAsync());
        Assert.Equal(before.PendingCost + 420, during.PendingCost);
        Assert.Equal(before.AccountDifference, during.AccountDifference);

        // 検収すると、検収日の売上原価の仕訳ができる。検収待ちの原価は減り、差は変わらない。
        var acceptance = Today.AddDays(1);
        await WithAsync(async sp =>
        {
            await sp.GetRequiredService<SalesSlipService>().AcceptAsync(slipId, acceptance, await RowVersionAsync(slipId));
            return 0;
        });
        var accepted = await SlipAsync(slipId);
        Assert.Equal(SalesSlipStatus.Posted, accepted.Status);
        Assert.Equal([(SystemAccountCodes.Merchandise, 0m, 420m), (SystemAccountCodes.CostOfSales, 420m, 0m)], await JournalAsync(accepted.CostJournalEntryId));
        Assert.Equal(acceptance, await DbAsync(db => db.JournalEntries.Where(j => j.Id == accepted.CostJournalEntryId).Select(j => j.EntryDate).SingleAsync()));
        var after = await WithAsync(sp => sp.GetRequiredService<IInventoryMaintenance>().CheckAsync());
        Assert.Equal(before.PendingCost, after.PendingCost);
        Assert.Equal(before.AccountDifference, after.AccountDifference);
    }

    [Fact]
    public async Task 検収前の出荷を取り消すと_出した原価のまま在庫に戻り_平均が変わっていても金額は変わらない()
    {
        var s = await SetupAsync(10, 1_050, RevenueRecognitionBasis.Acceptance);
        var slipId = await ShipAsync(await OrderAsync(s, 4), s.Warehouse);

        // 出荷のあとに、高い単価の在庫が入って、平均単価が変わる。
        await ReceiveAsync(s, 10, 500);
        Assert.Equal((16m, 5_630m), await StockAsync(s));

        await WithAsync(async sp =>
        {
            await sp.GetRequiredService<SalesSlipService>().CancelShipmentAsync(slipId, await RowVersionAsync(slipId));
            return 0;
        });

        // 今の平均（351円ほど）ではなく、出したときの420円で、4個戻る。
        Assert.Equal((20m, 6_050m), await StockAsync(s));
        Assert.Equal(SalesSlipStatus.Cancelled, (await SlipAsync(slipId)).Status);
        var movement = (await MovementsAsync(s)).Last();
        Assert.Equal((InventoryMovementKind.ShipmentReturn, 4m, 420m), (movement.Kind, movement.Quantity, movement.Amount));
    }

    [Fact]
    public async Task 赤伝は出したときの原価で在庫に戻し_売上原価の仕訳を赤仕訳で打ち消す()
    {
        var s = await SetupAsync(10, 1_050);
        var order = await OrderAsync(s, 4);
        var slipId = await ShipAsync(order, s.Warehouse);
        await ReceiveAsync(s, 10, 500);

        var redId = await WithAsync(sp => sp.GetRequiredService<SalesSlipService>().ReverseAsync(slipId, Today, RowVersionAsync(slipId).GetAwaiter().GetResult()));
        var red = await SlipAsync(redId);
        var original = await SlipAsync(slipId);

        Assert.Equal(SalesSlipStatus.Reversed, original.Status);
        Assert.Equal((-420m, SalesLineCostKind.StockIssue), (red.Lines.Single().CostAmount, red.Lines.Single().CostKind));
        Assert.Equal(s.Warehouse, red.WarehouseId);
        Assert.Equal((20m, 6_050m), await StockAsync(s));

        // 売上原価の仕訳は、同じ側の金額をマイナスにした赤仕訳。元の仕訳は変わらない。
        Assert.Equal([(SystemAccountCodes.Merchandise, 0m, -420m), (SystemAccountCodes.CostOfSales, -420m, 0m)], await JournalAsync(red.CostJournalEntryId));
        Assert.Equal([(SystemAccountCodes.Merchandise, 0m, 420m), (SystemAccountCodes.CostOfSales, 420m, 0m)], await JournalAsync(original.CostJournalEntryId));
        var movement = (await MovementsAsync(s)).Last();
        Assert.Equal((InventoryMovementKind.ShipmentReturn, red.SlipNumber, 4m, 420m), (movement.Kind, movement.DocumentNumber, movement.Quantity, movement.Amount));
    }

    /// <summary>訂正して、訂正後の伝票を返す。</summary>
    private Task<int> CorrectAsync(int slipId, decimal? quantity = null, decimal? price = null)
        => WithAsync(async sp =>
        {
            var service = sp.GetRequiredService<SalesSlipService>();
            var (_, input) = await service.PrepareCorrectionAsync(slipId);
            if (quantity is { } q)
            {
                input.Lines[0].Quantity = q;
            }

            if (price is { } p)
            {
                input.Lines[0].UnitPrice = p;
            }

            return await service.CorrectAsync(slipId, input);
        });

    [Fact]
    public async Task 訂正で数量を減らすと_減らした分だけ元の原価の比例で戻し_残りは元の原価を引き継ぐ()
    {
        var s = await SetupAsync(10, 1_050);
        var slipId = await ShipAsync(await OrderAsync(s, 4), s.Warehouse);
        await ReceiveAsync(s, 10, 500);

        var correctedId = await CorrectAsync(slipId, quantity: 3);
        var corrected = await SlipAsync(correctedId);

        // 4個・420円のうち1個を戻す：420 × 1 ÷ 4 = 105円。3個分は315円のまま。
        Assert.Equal((20m - 3, 6_050m - 315m + 0m), await StockAsync(s));
        Assert.Equal(315m, corrected.Lines.Single().CostAmount);
        Assert.Equal([(SystemAccountCodes.Merchandise, 0m, 315m), (SystemAccountCodes.CostOfSales, 315m, 0m)], await JournalAsync(corrected.CostJournalEntryId));
        var red = await DbAsync(db => db.SalesSlips.AsNoTracking().Include(x => x.Lines).SingleAsync(x => x.ReversalOfId == slipId));
        Assert.Equal(-420m, red.Lines.Single().CostAmount);
        Assert.Equal([(SystemAccountCodes.Merchandise, 0m, -420m), (SystemAccountCodes.CostOfSales, -420m, 0m)], await JournalAsync(red.CostJournalEntryId));

        // 在庫を動かした受払は、戻した1個（105円）だけ。
        var movement = (await MovementsAsync(s)).Last();
        Assert.Equal((InventoryMovementKind.ShipmentReturn, 1m, 105m, red.SlipNumber), (movement.Kind, movement.Quantity, movement.Amount, movement.DocumentNumber));
    }

    [Fact]
    public async Task 訂正で数量を増やすと_増えた分だけ今の原価で払い出し_数量も数量以外も変えないときは在庫を動かさない()
    {
        var s = await SetupAsync(10, 1_000);
        var order = await OrderAsync(s, 6);
        var slipId = await ShipAsync(order, s.Warehouse, 4);
        Assert.Equal((6m, 600m), await StockAsync(s));
        var movementsBefore = (await MovementsAsync(s)).Count;

        // 単価だけの訂正：在庫は動かさず、原価は400円のまま。
        var priceOnly = await SlipAsync(await CorrectAsync(slipId, price: 350));
        Assert.Equal((6m, 600m), await StockAsync(s));
        Assert.Equal(400m, priceOnly.Lines.Single().CostAmount);
        Assert.Equal(movementsBefore, (await MovementsAsync(s)).Count);

        // 4個を6個に：増えた2個を、今の平均（100円）で払い出して200円。原価は 400 + 200 = 600円。
        var more = await SlipAsync(await CorrectAsync(priceOnly.Id, quantity: 6));
        Assert.Equal((4m, 400m), await StockAsync(s));
        Assert.Equal(600m, more.Lines.Single().CostAmount);
        Assert.Equal([(SystemAccountCodes.Merchandise, 0m, 600m), (SystemAccountCodes.CostOfSales, 600m, 0m)], await JournalAsync(more.CostJournalEntryId));
    }

    [Fact]
    public async Task 訂正で増やした数量が在庫を超えるときは断って_元の伝票も在庫も変わらない()
    {
        var s = await SetupAsync(5, 500);
        var order = await OrderAsync(s, 8);
        var slipId = await ShipAsync(order, s.Warehouse, 4);

        await Assert.ThrowsAsync<DomainException>(() => CorrectAsync(slipId, quantity: 7));
        Assert.Equal((1m, 100m), await StockAsync(s));
        var original = await SlipAsync(slipId);
        Assert.Equal(SalesSlipStatus.Posted, original.Status);
        Assert.Equal(1, await DbAsync(db => db.SalesSlips.CountAsync(x => x.SalesOrderId == order)));
    }

    [Fact]
    public async Task 同じ商品への同時の出荷は_在庫の範囲で1件だけ通り_在庫がマイナスにならない()
    {
        var s = await SetupAsync(5, 500);
        var first = await OrderAsync(s, 4);
        var second = await OrderAsync(s, 4);

        async Task<bool> TryAsync(int order)
        {
            try
            {
                await ShipAsync(order, s.Warehouse);
                return true;
            }
            catch (DomainException)
            {
                return false;
            }
        }

        var results = await Task.WhenAll(TryAsync(first), TryAsync(second));
        Assert.Single(results, ok => ok);
        Assert.Equal((1m, 100m), await StockAsync(s));
        Assert.Equal(1, await DbAsync(db => db.SalesSlips.CountAsync(x => x.SalesOrderId == first || x.SalesOrderId == second)));
    }

    [Fact]
    public async Task 在庫管理の商品は_直接売上では扱えず_在庫管理でない商品は今までどおり()
    {
        var s = await SetupAsync(5, 500);
        var plain = await DbAsync(db => db.Products.Where(p => p.InventoryControl == InventoryControl.None).Select(p => p.Id).FirstAsync());

        async Task<int> DirectAsync(int product)
            => await WithAsync(sp => sp.GetRequiredService<DirectSaleService>().CreateDirectAsync(new DirectSaleInput
            {
                SubmissionToken = Guid.NewGuid(), CustomerId = s.Customer, SalesDate = Today,
                Lines = [new SalesOrderLineInput { ProductId = product, Quantity = 1, UnitPrice = 100 }],
            }));

        var ex = await Assert.ThrowsAsync<DomainException>(() => DirectAsync(s.Product));
        Assert.Contains("直接売上", ex.Message, StringComparison.Ordinal);
        Assert.Equal((5m, 500m), await StockAsync(s));
        Assert.True(await DirectAsync(plain) > 0);
    }

    [Fact]
    public async Task 在庫管理の商品のサンプルは_まだ出荷で扱えない()
    {
        var s = await SetupAsync(5, 500);
        var categoryId = await DbAsync(db => db.LineCategories.Where(c => c.SlipKind == SlipKind.SalesOrder && c.Behavior == LineBehavior.Sample).Select(c => c.Id).FirstAsync());
        var order = await WithAsync(sp => sp.GetRequiredService<SalesOrderService>().CreateAsync(new SalesOrderInput
        {
            CustomerId = s.Customer, OrderDate = Today,
            Lines = [new SalesOrderLineInput { LineCategoryId = categoryId, ProductId = s.Product, Quantity = 1, UnitPrice = 0 }],
        }));

        await Assert.ThrowsAsync<DomainException>(() => ShipAsync(order, s.Warehouse));
        Assert.Equal((5m, 500m), await StockAsync(s));
    }

    [Fact]
    public async Task 検収待ちの出荷がある商品は_在庫が0でも区分と評価方法を変えられない()
    {
        var s = await SetupAsync(4, 400, RevenueRecognitionBasis.Acceptance);
        var slipId = await ShipAsync(await OrderAsync(s, 4), s.Warehouse);
        Assert.Equal((0m, 0m), await StockAsync(s));

        var locks = await WithAsync(sp => sp.GetRequiredService<ProductService>().GetChangeLocksAsync(s.Product));
        Assert.Equal(Product.OpenPurchasingMessage, locks.InventorySettings);

        // 検収すると、片づく。
        await WithAsync(async sp =>
        {
            await sp.GetRequiredService<SalesSlipService>().AcceptAsync(slipId, Today, await RowVersionAsync(slipId));
            return 0;
        });
        Assert.Null((await WithAsync(sp => sp.GetRequiredService<ProductService>().GetChangeLocksAsync(s.Product))).InventorySettings);
    }

    [Fact]
    public async Task 画面は出荷元の倉庫を選んで登録でき_原価は原価の権限のある人だけに見せ_受払簿から伝票へ行ける()
    {
        var s = await SetupAsync(10, 1_050);
        var order = await OrderAsync(s, 4);
        var client = Factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        await client.DemoLoginAsync("admin@demo.local");

        var (form, _) = await client.GetFormAsync($"/SalesSlips/Create?orderId={order}");
        Assert.Contains("出荷元の倉庫", form, StringComparison.Ordinal);
        Assert.Contains($"value=\"{s.Warehouse}\"", form, StringComparison.Ordinal);

        // 倉庫を選ばないと、エラーで戻る（登録されない）。
        var (html, token) = await client.GetFormAsync($"/SalesSlips/Create?orderId={order}");
        var fields = new Dictionary<string, string>
        {
            ["OrderId"] = $"{order}",
            ["ShipmentDate"] = Today.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture),
            ["OrderRowVersion"] = System.Net.WebUtility.HtmlDecode(System.Text.RegularExpressions.Regex.Match(html, "name=\"OrderRowVersion\" value=\"([^\"]+)\"").Groups[1].Value),
            ["Lines[0].OrderLineNo"] = "1",
            ["Lines[0].Quantity"] = "4",
            ["WarehouseId"] = string.Empty,
        };
        var failed = await client.PostFormAsync("/SalesSlips/Create", token, fields);
        Assert.Equal(System.Net.HttpStatusCode.OK, failed.StatusCode);
        Assert.Contains("出荷元の倉庫を選択してください", await failed.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        Assert.Equal(0, await DbAsync(db => db.SalesSlips.CountAsync(x => x.SalesOrderId == order)));

        fields["WarehouseId"] = s.Warehouse.ToString(System.Globalization.CultureInfo.InvariantCulture);
        var posted = await client.PostFormAsync("/SalesSlips/Create", token, fields);
        Assert.Equal(System.Net.HttpStatusCode.Redirect, posted.StatusCode);
        var slipId = await DbAsync(db => db.SalesSlips.Where(x => x.SalesOrderId == order).Select(x => x.Id).SingleAsync());

        var (details, _) = await client.GetFormAsync($"/SalesSlips/Details/{slipId}");
        Assert.Contains("data-warehouse", details, StringComparison.Ordinal);
        Assert.Contains("data-line-cost", details, StringComparison.Ordinal);
        Assert.Contains("id=\"cost-journal\"", details, StringComparison.Ordinal);

        var (ledger, _) = await client.GetFormAsync($"/InventoryMovements?productCode={s.ProductCode}");
        Assert.Contains($"/SalesSlips/Details/{slipId}", ledger, StringComparison.Ordinal);

        // 営業部は、伝票は見られるが、原価は見られない。
        var sales = Factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        await sales.DemoLoginAsync("sales@demo.local");
        var (salesDetails, _) = await sales.GetFormAsync($"/SalesSlips/Details/{slipId}");
        Assert.Contains("data-warehouse", salesDetails, StringComparison.Ordinal);
        Assert.DoesNotContain("data-line-cost", salesDetails, StringComparison.Ordinal);
        Assert.DoesNotContain("id=\"cost-journal\"", salesDetails, StringComparison.Ordinal);
    }

    [Fact]
    public async Task 同じ送信番号の同時の2送信は_在庫をちょうど使い切る出荷でも_登録済みの伝票を返す()
    {
        var s = await SetupAsync(5, 500);
        var order = await OrderAsync(s, 5);
        var token = Guid.NewGuid();

        var ids = await Task.WhenAll(
            Enumerable.Range(0, 4).Select(async _ =>
            {
                try
                {
                    return await ShipAsync(order, s.Warehouse, token: token);
                }
                catch (ConcurrencyException)
                {
                    return 0;
                }
            }));

        // 在庫が1回分しかなくても、2つ目以降は「在庫が足りません」にならず、登録済みの伝票の Id が返る（失敗したのは、排他の競合だけ）。
        Assert.Single(ids.Where(i => i > 0).Distinct());
        Assert.Equal((0m, 0m), await StockAsync(s));
        Assert.Equal(1, await DbAsync(db => db.SalesSlips.CountAsync(x => x.SalesOrderId == order)));
    }

    [Fact]
    public async Task 区分を管理しないに変えたあとの赤伝で在庫が戻っても_管理するに戻せる()
    {
        var s = await SetupAsync(4, 400);
        var slipId = await ShipAsync(await OrderAsync(s, 4), s.Warehouse);
        Assert.Equal((0m, 0m), await StockAsync(s));

        // 在庫が0で、入荷も発注残も検収待ちもないので、管理しないに変えられる。
        await ChangeControlAsync(s, InventoryControl.None);
        await WithAsync(async sp =>
        {
            await sp.GetRequiredService<SalesSlipService>().ReverseAsync(slipId, Today, await RowVersionAsync(slipId));
            return 0;
        });
        Assert.Equal((4m, 400m), await StockAsync(s));

        // 戻った在庫があっても、管理するに戻せる（詰まらない）。管理するのまま、在庫を変える変更は、断る。
        Assert.Null((await WithAsync(sp => sp.GetRequiredService<ProductService>().GetChangeLocksAsync(s.Product))).InventorySettings);
        await ChangeControlAsync(s, InventoryControl.ByWarehouse);
        var locks = await WithAsync(sp => sp.GetRequiredService<ProductService>().GetChangeLocksAsync(s.Product));
        Assert.Equal(Product.StockRemainsMessage, locks.InventorySettings);
    }

    private async Task ChangeControlAsync(Setup s, InventoryControl control)
        => await WithAsync(async sp =>
        {
            var service = sp.GetRequiredService<ProductService>();
            var input = await service.GetForEditAsync(s.Product);
            input.InventoryControl = control;
            await service.UpdateAsync(s.Product, input);
            return 0;
        });

    [Fact]
    public async Task 起票日が出荷日より前の伝票を赤伝や訂正をしても_戻しの受払は出荷日より前にならない()
    {
        var s = await SetupAsync(10, 1_000, RevenueRecognitionBasis.SalesDate);
        var order = await OrderAsync(s, 6, daysAgo: 3);
        var slipId = await ShipAsync(order, s.Warehouse, 6, issueDate: Today.AddDays(-2));
        var slip = await SlipAsync(slipId);
        Assert.True(slip.SalesDate < slip.ShipmentDate);

        // 売上日（起票日）の売上で、訂正の戻しの日付は、売上の日付ではなく、出荷日以降。
        var corrected = await SlipAsync(await CorrectAsync(slipId, quantity: 4));
        var movements = await MovementsAsync(s);
        Assert.All(movements.Where(m => m.Kind == InventoryMovementKind.ShipmentReturn), m => Assert.True(m.MovementDate >= slip.ShipmentDate));
        Assert.Equal((6m, 600m), await StockAsync(s));
        Assert.Equal(SalesSlipStatus.Posted, corrected.Status);
    }

    [Fact]
    public async Task 割り切れない原価の訂正を重ねて赤伝まで切ると_在庫は元の評価額にぴったり戻る()
    {
        var s = await SetupAsync(10, 1_000);
        var slipId = await ShipAsync(await OrderAsync(s, 3), s.Warehouse);
        Assert.Equal((7m, 700m), await StockAsync(s));

        // 3個・300円 → 2個 → 1個 と減らし、最後に赤伝：丸めても、戻した額の合計は出した額と一致する。
        var two = await SlipAsync(await CorrectAsync(slipId, quantity: 2));
        Assert.Equal(200m, two.Lines.Single().CostAmount);
        var one = await SlipAsync(await CorrectAsync(two.Id, quantity: 1));
        Assert.Equal(100m, one.Lines.Single().CostAmount);
        await WithAsync(async sp =>
        {
            await sp.GetRequiredService<SalesSlipService>().ReverseAsync(one.Id, Today, await RowVersionAsync(one.Id));
            return 0;
        });
        Assert.Equal((10m, 1_000m), await StockAsync(s));
    }

    [Fact]
    public async Task 在庫が足りないときのエラーは_どの行の商品かを示す()
    {
        var s = await SetupAsync(2, 200);
        var ex = await Assert.ThrowsAsync<DomainException>(() => ShipAsync(OrderAsync(s, 5).GetAwaiter().GetResult(), s.Warehouse));
        Assert.Contains("1行目", ex.Message, StringComparison.Ordinal);
        Assert.Contains("在庫商品", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task 訂正で戻す額の円未満は四捨五入し_残す額と戻す額の合計は元の原価と一致する()
    {
        var s = await SetupAsync(3, 100);
        var slipId = await ShipAsync(await OrderAsync(s, 2), s.Warehouse);
        // 3個・100円から2個を出す：100 × 2 ÷ 3 = 66.67 → 67円。在庫は 1個・33円。
        Assert.Equal((1m, 33m), await StockAsync(s));
        Assert.Equal(67m, (await SlipAsync(slipId)).Lines.Single().CostAmount);

        // 2個を1個に訂正：残す原価は 67 × 1 ÷ 2 = 33.5 → 34円（四捨五入）、戻す原価は 67 − 34 = 33円。
        var corrected = await SlipAsync(await CorrectAsync(slipId, quantity: 1));
        Assert.Equal(34m, corrected.Lines.Single().CostAmount);
        Assert.Equal((2m, 66m), await StockAsync(s));
    }
}
