using System.Globalization;
using BusinessCore.Application.Abstractions;
using BusinessCore.Application.Common;
using BusinessCore.Application.Lookup;
using BusinessCore.Application.Reports;
using BusinessCore.Domain.Common;
using BusinessCore.Domain.Masters;
using BusinessCore.Domain.Tax;
using Microsoft.EntityFrameworkCore;

namespace BusinessCore.Application.Sales;

/// <summary>売上明細一覧の条件。</summary>
/// <param name="From">売上日の開始。</param>
/// <param name="To">売上日の終了。</param>
/// <param name="Sort">並び。</param>
/// <param name="StaffCode">売上伝票の担当者の社員コード（指定なしは全員）。</param>
/// <param name="CustomerCodeFrom">得意先コードの開始。</param>
/// <param name="CustomerCodeTo">得意先コードの終了。</param>
/// <param name="ProductCode">商品コード（指定なしは全商品）。</param>
public sealed record SalesDetailListQuery(
    DateOnly From, DateOnly To, SalesDetailSort Sort = SalesDetailSort.Date,
    string? StaffCode = null, string? CustomerCodeFrom = null, string? CustomerCodeTo = null, string? ProductCode = null);

/// <summary>
/// 売上明細一覧。売上日の期間の売上伝票の明細を、1明細1行で並べる（赤伝・返品・値引きを含む）。
/// 並びによって、得意先や商品ごとの小計を付ける。人が見る一覧で、連携ツールに渡す CSV（<see cref="SalesDetailCsvService"/>）とは別。
/// </summary>
/// <param name="db">データベース。</param>
/// <param name="renderer">PDF を作る処理。</param>
public sealed class SalesDetailListService(IAppDbContext db, ISalesDetailListRenderer renderer)
{
    /// <summary>商品のない明細を、並び順の最後にするための文字。</summary>
    private const string LastKey = "\uFFFF";

    /// <summary>一覧を作る。</summary>
    /// <param name="query">条件。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>一覧。</returns>
    public async Task<SalesDetailListModel> BuildAsync(SalesDetailListQuery query, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        if (query.From > query.To)
        {
            throw new DomainException("売上日の開始は、終了以前の日付にしてください。");
        }

        if (!Enum.IsDefined(query.Sort))
        {
            throw new DomainException("並びの指定が正しくありません。");
        }

        // 担当者は、売上伝票に付いている担当者で絞る（得意先マスタの今の担当者ではない）ので、コードの範囲だけを読み込む。
        var targets = await ReportTargets.LoadAsync(db, null, query.CustomerCodeFrom, query.CustomerCodeTo, ct, "得意先");
        var staff = await ReportTargets.FindStaffAsync(db, query.StaffCode, ct);
        var product = await FindProductAsync(query.ProductCode, ct);

        var rows = await LoadRowsAsync(query, targets.CustomerIds, staff?.Id, product?.Id, ct);
        var description = string.Join("　", new[]
        {
            staff is null ? null : $"担当者：{staff.Code} {staff.Name}",
            targets.Description.Length == 0 ? null : targets.Description,
            product is null ? null : $"商品：{product.Code} {product.Name}",
        }.OfType<string>());
        return new SalesDetailListModel(query.From, query.To, description, query.Sort, Arrange(rows, query.Sort), Totals(rows));
    }

    /// <summary>一覧を CSV にする。表計算ソフトで加工できるように、得意先と商品のコードと名称を別の列にして、小計・合計の行は入れない。</summary>
    /// <param name="query">条件。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>CSV の中身（BOM 付き UTF-8）。</returns>
    public async Task<byte[]> CreateCsvAsync(SalesDetailListQuery query, CancellationToken ct = default)
    {
        var model = await BuildAsync(query, ct);
        string[] header =
        [
            "売上日", "伝票番号", "行", "得意先コード", "得意先名", "商品コード", "商品名", "区分",
            "数量", "単位", "単価", "金額（税抜）", "税区分", "備考",
        ];
        var lines = model.Entries.Where(e => e.Line is not null).Select(e => e.Line!).Select(l => (string[])
        [
            Csv.Date(l.Date), Csv.Text(l.SlipNumber), l.LineNo.ToString(CultureInfo.InvariantCulture),
            Csv.Text(l.CustomerCode), Csv.Text(l.CustomerName), Csv.Text(l.ProductCode), Csv.Text(l.ProductName), Csv.Text(l.Category),
            Csv.Number(l.Quantity), Csv.Text(l.Unit), Csv.Number(l.UnitPrice), Csv.Amount(l.Amount), Csv.Text(l.TaxCategory), Csv.Text(l.Note),
        ]);
        return Csv.Write(new[] { header }.Concat(lines));
    }

    /// <summary>一覧を PDF にする。</summary>
    /// <param name="query">条件。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>PDF の中身。</returns>
    public async Task<byte[]> CreatePdfAsync(SalesDetailListQuery query, CancellationToken ct = default)
        => renderer.Render(await BuildAsync(query, ct));

    /// <summary>商品コードから商品を探す。指定がなければ null。</summary>
    /// <param name="code">商品コード。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>商品の Id・コード・名称。指定がなければ null。</returns>
    /// <exception cref="DomainException">商品がないとき。</exception>
    private async Task<ProductKey?> FindProductAsync(string? code, CancellationToken ct)
    {
        var normalized = MasterLookupService.NormalizeCode(code);
        if (string.IsNullOrEmpty(normalized))
        {
            return null;
        }

        return await db.Products.AsNoTracking().Where(p => p.Code == normalized)
                .Select(p => new ProductKey(p.Id, p.Code, p.Name)).FirstOrDefaultAsync(ct)
            ?? throw new DomainException($"商品コード「{normalized}」の商品がありません。");
    }

    /// <summary>条件に合う明細を読む。売上日がある伝票を対象にする（未検収・出荷取消は売上日がない）。</summary>
    /// <param name="query">条件。</param>
    /// <param name="customerIds">条件に合う得意先の Id。指定なしは null。</param>
    /// <param name="staffId">絞り込む担当者の Id。指定なしは null。</param>
    /// <param name="productId">絞り込む商品の Id。指定なしは null。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>明細。</returns>
    private async Task<List<Row>> LoadRowsAsync(
        SalesDetailListQuery query, IReadOnlySet<int>? customerIds, int? staffId, int? productId, CancellationToken ct)
    {
        var from = query.From;
        var to = query.To;
        var slips = db.SalesSlips.AsNoTracking().Where(s => s.SalesDate >= from && s.SalesDate <= to);
        if (staffId is { } sid)
        {
            slips = slips.Where(s => s.StaffEmployeeId == sid);
        }

        if (customerIds is not null)
        {
            var ids = customerIds.ToList();
            slips = slips.Where(s => ids.Contains(s.CustomerId));
        }

        var lines = from s in slips
                    from l in s.Lines
                    select new
                    {
                        s.Id, s.SlipNumber, SalesDate = s.SalesDate!.Value, s.CustomerId, IsReversal = s.ReversalOfId != null,
                        l.LineNo, l.ProductId, l.CategoryName, l.ProductName, l.Unit, l.BaseUnit, l.ConversionQuantity,
                        l.Quantity, l.UnitPrice, l.Behavior, l.TaxCategory, l.Amount, l.TaxDelta, l.RelatedSlipNumber,
                    };
        if (productId is { } pid)
        {
            lines = lines.Where(l => l.ProductId == pid);
        }

        var loaded = await lines.ToListAsync(ct);
        var customerKeys = loaded.Select(l => l.CustomerId).Distinct().ToList();
        var customers = await db.Customers.AsNoTracking().Where(c => customerKeys.Contains(c.Id))
            .ToDictionaryAsync(c => c.Id, c => (c.Code, c.Name), ct);
        var productKeys = loaded.Select(l => l.ProductId).OfType<int>().Distinct().ToList();
        var products = await db.Products.AsNoTracking().Where(p => productKeys.Contains(p.Id))
            .ToDictionaryAsync(p => p.Id, p => (p.Code, p.Name), ct);

        return loaded.Select(l =>
        {
            // 調整の行は、伝票の詳細や納品書と同じく、数量・単位・単価を空にする（数量1×単価0に見えるため）。
            var adjustment = l.Behavior.IsAdjustment();
            var master = l.ProductId is { } id && products.TryGetValue(id, out var found) ? found : (Code: string.Empty, Name: string.Empty);
            return new Row(
                new SalesDetailLine(
                    l.Id, l.SalesDate, l.SlipNumber, l.LineNo, customers[l.CustomerId].Code, customers[l.CustomerId].Name,
                    master.Code, l.ProductName, l.CategoryName, adjustment ? null : l.Quantity, adjustment ? string.Empty : l.Unit,
                    adjustment ? null : l.UnitPrice, l.Amount, TaxName(l.TaxCategory), Note(l.IsReversal, l.RelatedSlipNumber, l.TaxDelta)),
                l.CustomerId, l.ProductId, SalesSummaryService.SignedQuantity(l.Behavior, l.Quantity * l.ConversionQuantity), l.BaseUnit,
                master.Code.Length > 0 ? $"{master.Code} {master.Name}" : "商品なし");
        }).ToList();
    }

    /// <summary>明細と小計を、並びの順に並べる。</summary>
    /// <param name="rows">明細。</param>
    /// <param name="sort">並び。</param>
    /// <returns>明細の行と小計の行。</returns>
    private static List<SalesDetailEntry> Arrange(List<Row> rows, SalesDetailSort sort)
    {
        var entries = new List<SalesDetailEntry>();

        // 明細の行を、売上日・伝票番号・行の順に足す。
        void AddDetails(IEnumerable<Row> group)
            => entries.AddRange(group.OrderBy(r => r.Line.Date).ThenBy(r => r.Line.SlipNumber, StringComparer.Ordinal).ThenBy(r => r.Line.LineNo)
                .Select(r => new SalesDetailEntry(r.Line, string.Empty, 0, null)));

        // 小計の行を足す。
        void AddSubtotal(string label, int level, IReadOnlyCollection<Row> group)
            => entries.Add(new SalesDetailEntry(null, $"{label}　小計", level, Totals(group)));

        // 商品の並び順（商品コードの順。商品のない明細は最後）。小計の見出しは、マスタの今の名称（Row.ProductLabel）を使う。
        static string ProductSort(Row r) => r.Line.ProductCode.Length > 0 ? r.Line.ProductCode : LastKey;
        static string ProductLabel(Row r) => r.ProductLabel;

        switch (sort)
        {
            case SalesDetailSort.Date:
                AddDetails(rows);
                break;
            case SalesDetailSort.Customer:
                foreach (var customer in rows.GroupBy(r => r.CustomerId).OrderBy(g => g.First().Line.CustomerCode, StringComparer.Ordinal))
                {
                    AddDetails(customer);
                    AddSubtotal(customer.First().Line.Customer, 1, [.. customer]);
                }

                break;
            case SalesDetailSort.Product:
                foreach (var product in rows.GroupBy(r => r.ProductId).OrderBy(g => ProductSort(g.First()), StringComparer.Ordinal))
                {
                    AddDetails(product);
                    AddSubtotal(ProductLabel(product.First()), 1, [.. product]);
                }

                break;
            default:
                foreach (var customer in rows.GroupBy(r => r.CustomerId).OrderBy(g => g.First().Line.CustomerCode, StringComparer.Ordinal))
                {
                    foreach (var product in customer.GroupBy(r => r.ProductId).OrderBy(g => ProductSort(g.First()), StringComparer.Ordinal))
                    {
                        AddDetails(product);
                        AddSubtotal(ProductLabel(product.First()), 1, [.. product]);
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
    private static SalesDetailTotals Totals(IReadOnlyCollection<Row> rows)
    {
        var single = rows.Count > 0
            && rows.All(r => r.ProductId is not null)
            && rows.Select(r => r.ProductId).Distinct().Count() == 1
            && rows.Select(r => r.BaseUnit).Distinct().Count() == 1;
        return new SalesDetailTotals(
            rows.Count, single ? rows.Sum(r => r.BaseQuantity) : null, single ? rows.First().BaseUnit : string.Empty, rows.Sum(r => r.Line.Amount));
    }

    /// <summary>税区分の表示。</summary>
    /// <param name="category">税区分。</param>
    /// <returns>表示。</returns>
    private static string TaxName(TaxCategory category) => category switch
    {
        TaxCategory.Standard => "標準税率",
        TaxCategory.Reduced => "軽減税率",
        TaxCategory.Exempt => "非課税",
        _ => category.ToString(),
    };

    /// <summary>備考（赤伝、調整の元伝票番号）。</summary>
    /// <param name="isReversal">赤伝か。</param>
    /// <param name="relatedSlipNumber">調整の元伝票番号。</param>
    /// <param name="taxDelta">消費税だけの調整額（金額に入らない分）。</param>
    /// <returns>備考。</returns>
    private static string Note(bool isReversal, string? relatedSlipNumber, decimal taxDelta)
        => string.Join(" ", new[]
        {
            isReversal ? "赤伝" : null,
            string.IsNullOrEmpty(relatedSlipNumber) ? null : $"元伝票 {relatedSlipNumber}",
            taxDelta == 0 ? null : $"消費税のみ {taxDelta.ToString("+#,##0;-#,##0", CultureInfo.InvariantCulture)} 円",
        }.OfType<string>());

    /// <summary>絞り込む商品。</summary>
    /// <param name="Id">商品の Id。</param>
    /// <param name="Code">商品コード。</param>
    /// <param name="Name">商品名。</param>
    private sealed record ProductKey(int Id, string Code, string Name);

    /// <summary>一覧の元になる明細1件と、小計に使う値。</summary>
    /// <param name="Line">表示する明細。</param>
    /// <param name="CustomerId">得意先の Id。</param>
    /// <param name="ProductId">商品の Id（品名を直接入力した行は null）。</param>
    /// <param name="BaseQuantity">小計に使う数量（基本単位。返品はマイナス、物でない行は0）。</param>
    /// <param name="BaseUnit">基本単位の名称。</param>
    /// <param name="ProductLabel">商品の小計の見出し（マスタの今の「コード 名称」。商品のない行は「商品なし」）。</param>
    private sealed record Row(SalesDetailLine Line, int CustomerId, int? ProductId, decimal BaseQuantity, string BaseUnit, string ProductLabel);
}
