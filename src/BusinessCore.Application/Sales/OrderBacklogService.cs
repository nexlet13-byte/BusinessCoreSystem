using System.Globalization;
using BusinessCore.Application.Abstractions;
using BusinessCore.Application.Common;
using BusinessCore.Application.Reports;
using BusinessCore.Domain.Masters;
using BusinessCore.Domain.Common;
using BusinessCore.Domain.Sales;
using Microsoft.EntityFrameworkCore;

namespace BusinessCore.Application.Sales;

/// <summary>受注残一覧の条件。</summary>
/// <param name="From">受注日の開始（指定なしは null）。</param>
/// <param name="To">受注日の終了（指定なしは null）。</param>
/// <param name="Sort">並び。</param>
/// <param name="StaffCode">受注の担当者の社員コード（指定なしは全員）。</param>
/// <param name="CustomerCodeFrom">得意先コードの開始。</param>
/// <param name="CustomerCodeTo">得意先コードの終了。</param>
/// <param name="ProductCode">商品コード（指定なしは全商品）。</param>
/// <param name="OverdueOnly">希望納期を過ぎた受注残だけにするか。</param>
public sealed record OrderBacklogQuery(
    DateOnly? From, DateOnly? To, OrderBacklogSort Sort = OrderBacklogSort.Date, string? StaffCode = null,
    string? CustomerCodeFrom = null, string? CustomerCodeTo = null, string? ProductCode = null, bool OverdueOnly = false);

/// <summary>
/// 受注残一覧。いま受注残がある受注明細（受注数量 − 出荷済 − 失注 &gt; 0）を、1明細1行で並べる。
/// 「いま」の残を出す帳票で、過去のある日の受注残は出さない。並びによって、得意先や商品ごとの小計を付ける。
/// </summary>
/// <param name="db">データベース。</param>
/// <param name="renderer">PDF を作る処理。</param>
/// <param name="timeProvider">今日の日付を決める時計。</param>
public sealed class OrderBacklogService(IAppDbContext db, IOrderBacklogRenderer renderer, TimeProvider timeProvider)
{
    /// <summary>商品や希望納期のない明細を、並び順の最後にするための文字。</summary>
    private const string LastKey = "\uFFFF";

    /// <summary>一覧を作る。</summary>
    /// <param name="query">条件。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>一覧。</returns>
    public async Task<OrderBacklogModel> BuildAsync(OrderBacklogQuery query, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        if (query.From > query.To)
        {
            throw new DomainException("受注日の開始は、終了以前の日付にしてください。");
        }

        if (!Enum.IsDefined(query.Sort))
        {
            throw new DomainException("並びの指定が正しくありません。");
        }

        // 担当者は、受注に付いている担当者で絞る（得意先マスタの今の担当者ではない）ので、コードの範囲だけを読み込む。
        var targets = await ReportTargets.LoadAsync(db, null, query.CustomerCodeFrom, query.CustomerCodeTo, ct, "得意先");
        var staff = await ReportTargets.FindStaffAsync(db, query.StaffCode, ct);
        var product = await ReportTargets.FindProductAsync(db, query.ProductCode, ct);
        var today = timeProvider.Today();

        var rows = await LoadRowsAsync(query, targets.Scope(db.Customers), staff?.Id, product?.Id, today, ct);
        var description = string.Join("　", new[]
        {
            query.From is null && query.To is null ? null : $"受注日：{Range(query.From, query.To)}",
            staff is null ? null : $"担当者：{staff.Code} {staff.Name}",
            targets.Description.Length == 0 ? null : targets.Description,
            product is null ? null : $"商品：{product.Code} {product.Name}",
            query.OverdueOnly ? "納期超過のみ" : null,
        }.OfType<string>());
        return new OrderBacklogModel(today, description, query.Sort, Arrange(rows, query.Sort), Totals(rows));
    }

    /// <summary>一覧を CSV にする。表計算ソフトで加工できるように、数量は基準単位の数値にして、小計・合計の行は入れない。</summary>
    /// <param name="query">条件。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>CSV の中身（BOM 付き UTF-8）。</returns>
    public async Task<byte[]> CreateCsvAsync(OrderBacklogQuery query, CancellationToken ct = default)
    {
        var model = await BuildAsync(query, ct);
        string[] header =
        [
            "受注日", "受注番号", "行", "得意先コード", "得意先名", "商品コード", "商品名", "区分", "希望納期",
            "受注数量", "出荷済", "受注残", "基準単位", "受注の単位", "換算数量", "単価（受注の単位）", "受注残金額（税抜。内税の行は税込）", "備考",
        ];
        var lines = model.Entries.Where(e => e.Line is not null).Select(e => e.Line!).Select(l => (string[])
        [
            Csv.Date(l.OrderDate), Csv.Text(l.OrderNumber), l.LineNo.ToString(CultureInfo.InvariantCulture),
            Csv.Text(l.CustomerCode), Csv.Text(l.CustomerName), Csv.Text(l.ProductCode), Csv.Text(l.ProductName), Csv.Text(l.Category),
            l.RequestedDate is { } requested ? Csv.Date(requested) : string.Empty,
            Csv.Number(l.OrderedQuantity), Csv.Number(l.ShippedQuantity), Csv.Number(l.RemainingQuantity),
            Csv.Text(l.BaseUnit), Csv.Text(l.Unit), Csv.Number(l.ConversionQuantity), Csv.Number(l.UnitPrice),
            Csv.Amount(l.RemainingAmount), Csv.Text(l.Note),
        ]);
        return Csv.Write(new[] { header }.Concat(lines));
    }

    /// <summary>一覧を PDF にする。</summary>
    /// <param name="query">条件。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>PDF の中身。</returns>
    public async Task<byte[]> CreatePdfAsync(OrderBacklogQuery query, CancellationToken ct = default)
        => renderer.Render(await BuildAsync(query, ct));

    /// <summary>期間の表示（片方だけの指定もある）。</summary>
    /// <param name="from">開始。</param>
    /// <param name="to">終了。</param>
    /// <returns>「2030/03/01〜2030/03/31」のような表示。</returns>
    private static string Range(DateOnly? from, DateOnly? to)
        => $"{from?.ToString("yyyy/MM/dd", CultureInfo.InvariantCulture)}〜{to?.ToString("yyyy/MM/dd", CultureInfo.InvariantCulture)}";

    /// <summary>条件に合う、受注残のある明細を読む。取り消した受注は含めない。</summary>
    /// <param name="query">条件。</param>
    /// <param name="scope">条件に合う得意先の問い合わせ（EXISTS に使う）。指定なしは null。</param>
    /// <param name="staffId">絞り込む担当者の Id。指定なしは null。</param>
    /// <param name="productId">絞り込む商品の Id。指定なしは null。</param>
    /// <param name="today">今日（納期超過の基準日）。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>明細。</returns>
    private async Task<List<Row>> LoadRowsAsync(
        OrderBacklogQuery query, IQueryable<Customer>? scope, int? staffId, int? productId, DateOnly today, CancellationToken ct)
    {
        // 受注残があるのは「受注」か「一部出荷」の受注だけ（出荷済・失注・取消は残がない。状態の決め方は SalesOrder.RecalculateStatus）。
        var orders = db.SalesOrders.AsNoTracking()
            .Where(o => o.Status == SalesOrderStatus.Ordered || o.Status == SalesOrderStatus.PartiallyShipped);
        if (query.From is { } from)
        {
            orders = orders.Where(o => o.OrderDate >= from);
        }

        if (query.To is { } to)
        {
            orders = orders.Where(o => o.OrderDate <= to);
        }

        if (staffId is { } sid)
        {
            orders = orders.Where(o => o.StaffEmployeeId == sid);
        }

        if (scope is not null)
        {
            orders = orders.Where(o => scope.Any(c => c.Id == o.CustomerId));
        }

        if (query.OverdueOnly)
        {
            orders = orders.Where(o => o.RequestedDeliveryDate != null && o.RequestedDeliveryDate < today);
        }

        // 受注残 = 受注数量（基準単位） − 出荷済 − 失注。計算プロパティは SQL にならないので、式を書く。
        // 受注残の数量と金額は明細のメソッドで求めるため、明細はエンティティのまま読む（読み取り専用で追跡しない）。
        var lines = from o in orders
                    from l in o.Lines
                    where l.Quantity * l.ConversionQuantity - l.ShippedQuantity - l.LostQuantity > 0
                    select new { Order = new { o.Id, o.OrderNumber, o.OrderDate, o.RequestedDeliveryDate, o.CustomerId, o.AmountRounding }, Line = l };
        if (productId is { } pid)
        {
            lines = lines.Where(x => x.Line.ProductId == pid);
        }

        // 得意先と商品の名称は、本体の問い合わせの結合で一緒に読む（Id の一覧を IN 句で渡さない）。商品のない明細は左結合で残す。
        var loaded = await (
            from x in lines
            join c in db.Customers.AsNoTracking() on x.Order.CustomerId equals c.Id
            join p in db.Products.AsNoTracking() on x.Line.ProductId equals (int?)p.Id into products
            from product in products.DefaultIfEmpty()
            select new { x.Order, x.Line, CustomerCode = c.Code, CustomerName = c.Name, ProductCode = product == null ? null : product.Code, ProductMasterName = product == null ? null : product.Name })
            .ToListAsync(ct);

        return loaded.Select(x =>
        {
            var l = x.Line;
            var master = (Code: x.ProductCode ?? string.Empty, Name: x.ProductMasterName ?? string.Empty);
            var customer = (Code: x.CustomerCode, Name: x.CustomerName);
            var remaining = l.RemainingQuantity;
            var overdue = x.Order.RequestedDeliveryDate is { } requested && requested < today;
            // 一度も出荷・失注していない明細は、受注の金額（直した金額を含む）。全部出荷したときの売上と同じ（SalesSlip.ShipmentAmount）。
            // 一部だけ出荷した残は、出荷と同じく数量×単価から求める。
            var amount = remaining == l.BaseQuantity ? l.Amount : l.AmountOfBaseQuantity(remaining, x.Order.AmountRounding);
            return new Row(
                new OrderBacklogLine(
                    x.Order.Id, x.Order.OrderDate, x.Order.OrderNumber, l.LineNo, customer.Code, customer.Name, master.Code, l.ProductName,
                    l.CategoryName, x.Order.RequestedDeliveryDate, l.BaseQuantity, l.ShippedQuantity, remaining, l.ConversionQuantity,
                    l.Unit, l.BaseUnit, l.UnitPrice, amount, overdue, l.IsTaxInclusive),
                x.Order.CustomerId, l.ProductId, SalesSummaryService.SignedQuantity(l.Behavior, remaining),
                master.Code.Length > 0 ? $"{master.Code} {master.Name}" : "商品なし");
        }).ToList();
    }

    /// <summary>明細と小計を、並びの順に並べる。</summary>
    /// <param name="rows">明細。</param>
    /// <param name="sort">並び。</param>
    /// <returns>明細の行と小計の行。</returns>
    private static List<OrderBacklogEntry> Arrange(List<Row> rows, OrderBacklogSort sort)
    {
        var entries = new List<OrderBacklogEntry>();

        // 明細の行を、受注日・受注番号・行の順に足す（納期順は、希望納期・受注日・受注番号・行の順。納期のない明細は最後）。
        void AddDetails(IEnumerable<Row> group)
        {
            var ordered = sort == OrderBacklogSort.Delivery
                ? group.OrderBy(r => r.Line.RequestedDate is null).ThenBy(r => r.Line.RequestedDate).ThenBy(r => r.Line.OrderDate)
                : group.OrderBy(r => r.Line.OrderDate);
            entries.AddRange(ordered.ThenBy(r => r.Line.OrderNumber, StringComparer.Ordinal).ThenBy(r => r.Line.LineNo)
                .Select(r => new OrderBacklogEntry(r.Line, string.Empty, 0, null)));
        }

        // 小計の行を足す。
        void AddSubtotal(string label, int level, IReadOnlyCollection<Row> group)
            => entries.Add(new OrderBacklogEntry(null, $"{label}　小計", level, Totals(group)));

        // 商品の並び順（商品コードの順。商品のない明細は最後）。小計の見出しは、マスタの今の名称（Row.ProductLabel）を使う。
        static string ProductSort(Row r) => r.Line.ProductCode.Length > 0 ? r.Line.ProductCode : LastKey;

        switch (sort)
        {
            case OrderBacklogSort.Date:
            case OrderBacklogSort.Delivery:
                AddDetails(rows);
                break;
            case OrderBacklogSort.Customer:
                foreach (var customer in rows.GroupBy(r => r.CustomerId).OrderBy(g => g.First().Line.CustomerCode, StringComparer.Ordinal))
                {
                    AddDetails(customer);
                    AddSubtotal(customer.First().Line.Customer, 1, [.. customer]);
                }

                break;
            case OrderBacklogSort.Product:
                foreach (var product in rows.GroupBy(r => r.ProductId).OrderBy(g => ProductSort(g.First()), StringComparer.Ordinal))
                {
                    AddDetails(product);
                    AddSubtotal(product.First().ProductLabel, 1, [.. product]);
                }

                break;
            default:
                foreach (var customer in rows.GroupBy(r => r.CustomerId).OrderBy(g => g.First().Line.CustomerCode, StringComparer.Ordinal))
                {
                    foreach (var product in customer.GroupBy(r => r.ProductId).OrderBy(g => ProductSort(g.First()), StringComparer.Ordinal))
                    {
                        AddDetails(product);
                        AddSubtotal(product.First().ProductLabel, 1, [.. product]);
                    }

                    AddSubtotal(customer.First().Line.Customer, 2, [.. customer]);
                }

                break;
        }

        return entries;
    }

    /// <summary>明細を合計する。数量は、商品と単位が1つだけのまとまりに限って出す（単位が違う商品を足さない）。</summary>
    /// <param name="rows">明細。</param>
    /// <returns>合計。</returns>
    private static OrderBacklogTotals Totals(IReadOnlyCollection<Row> rows)
    {
        var single = rows.Count > 0
            && rows.All(r => r.ProductId is not null)
            && rows.Select(r => r.ProductId).Distinct().Count() == 1
            && rows.Select(r => r.Line.BaseUnit).Distinct().Count() == 1;
        return new OrderBacklogTotals(
            rows.Count, single ? rows.Sum(r => r.BaseQuantity) : null, single ? rows.First().Line.BaseUnit : string.Empty,
            rows.Where(r => !r.Line.IsTaxInclusive).Sum(r => r.Line.RemainingAmount),
            rows.Where(r => r.Line.IsTaxInclusive).Sum(r => r.Line.RemainingAmount));
    }

    /// <summary>一覧の元になる明細1件と、小計に使う値。</summary>
    /// <param name="Line">表示する明細。</param>
    /// <param name="CustomerId">得意先の Id。</param>
    /// <param name="ProductId">商品の Id（品名を直接入力した行は null）。</param>
    /// <param name="BaseQuantity">小計に使う数量（基準単位。返品はマイナス、物でない行は0）。</param>
    /// <param name="ProductLabel">商品の小計の見出し（マスタの今の「コード 名称」。商品のない行は「商品なし」）。</param>
    private sealed record Row(OrderBacklogLine Line, int CustomerId, int? ProductId, decimal BaseQuantity, string ProductLabel);
}
