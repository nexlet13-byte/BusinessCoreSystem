using System.Diagnostics;
using BusinessCore.Application.Abstractions;
using BusinessCore.Application.Home;
using BusinessCore.Application.Sales;
using BusinessCore.Domain.Masters;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit.Abstractions;

namespace BusinessCore.IntegrationTests;

/// <summary>
/// ホームのダッシュボードの測定（手動で実行する）。得意先を増やして、受注と出荷・売上を作り、ホームの集計にかかる時間を測る。
/// 普段のテストでは飛ばす。測るときは、Skip を外して、環境変数 HOME_MEASURE_CUSTOMERS（得意先の数。既定は200）を指定して実行する。
/// 得意先はすべて、今日が締日にしてある（請求締めの確認が、全員を調べる最も重い場合）。
/// </summary>
public class HomeDashboardMeasurement(BusinessCoreWebFactory factory, ITestOutputHelper output) : IntegrationTestBase(factory), IClassFixture<BusinessCoreWebFactory>
{
    private DateOnly Today => Factory.Services.GetRequiredService<TimeProvider>().Today();

    [Fact(Skip = "測定用（手動で実行する）")]
    public async Task ホームの集計にかかる時間を測る()
    {
        var count = int.TryParse(Environment.GetEnvironmentVariable("HOME_MEASURE_CUSTOMERS"), out var n) ? n : 200;
        var productId = await DbAsync(db => db.Products.Where(p => p.Code == "P-2001").Select(p => p.Id).SingleAsync());
        var tag = Guid.NewGuid().ToString("N")[..4];

        var built = Stopwatch.StartNew();
        for (var i = 0; i < count; i++)
        {
            var customerId = await DbAsync(async db =>
            {
                var customer = new Customer { Code = $"M{tag}{i:D5}", Name = $"測定{i}", ClosingDayValues = [Today.Day] };
                db.Add(customer);
                await db.SaveChangesAsync();
                return customer.Id;
            });

            // 出荷して売上にした受注（請求の対象）と、納期を過ぎた受注残。
            for (var k = 0; k < 3; k++)
            {
                var order = await OrderAsync(customerId, productId, Today.AddDays(-2 - k));
                await WithAsync(async sp =>
                {
                    var shipments = sp.GetRequiredService<ShipmentService>();
                    var (_, input) = await shipments.PrepareAsync(order);
                    return await shipments.CreateAsync(input);
                });
            }

            await OrderAsync(customerId, productId, Today.AddDays(-1));
        }

        output.WriteLine($"データ作成: 得意先 {count} 社、受注 {count * 4} 件、出荷・売上 {count * 3} 件（{built.Elapsed.TotalSeconds:F1} 秒）");

        // 1回目は、問い合わせの準備などで遅くなるので、捨てる。
        await BuildAsync(new HomeDashboardScope(true, true, true, true, true, true));
        foreach (var (name, scope) in new (string, HomeDashboardScope)[]
        {
            ("売上", new(true, false, false, false, false, false)),
            ("受注残", new(false, true, false, false, false, false)),
            ("売掛金（残高＋期限超過）", new(false, false, true, false, false, false)),
            ("請求締め（今日が締日）", new(false, false, false, true, false, false)),
            ("未消込の入金", new(false, false, false, false, true, false)),
            ("在庫評価額", new(false, false, false, false, false, true)),
            ("全部", new(true, true, true, true, true, true)),
        })
        {
            var times = new List<double>();
            for (var r = 0; r < 3; r++)
            {
                var watch = Stopwatch.StartNew();
                await BuildAsync(scope);
                times.Add(watch.Elapsed.TotalMilliseconds);
            }

            output.WriteLine($"{name}: {string.Join(" / ", times.Select(t => $"{t:F0}ms"))}");
        }
    }

    private Task<HomeDashboardModel> BuildAsync(HomeDashboardScope scope)
        => WithAsync(sp => sp.GetRequiredService<HomeDashboardService>().BuildAsync(scope));

    private Task<int> OrderAsync(int customerId, int productId, DateOnly requested)
        => WithAsync(sp => sp.GetRequiredService<SalesOrderService>().CreateAsync(new SalesOrderInput
        {
            CustomerId = customerId, OrderDate = Today.AddDays(-5), RequestedDeliveryDate = requested,
            Lines = [new SalesOrderLineInput { ProductId = productId, Quantity = 1, UnitPrice = 1_000 }],
        }));
}
