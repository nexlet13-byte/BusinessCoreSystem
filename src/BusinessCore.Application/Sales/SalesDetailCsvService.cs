using System.Globalization;
using BusinessCore.Application.Abstractions;
using BusinessCore.Application.Common;
using BusinessCore.Domain.Common;
using BusinessCore.Domain.Sales;
using Microsoft.EntityFrameworkCore;

namespace BusinessCore.Application.Sales;

/// <summary>
/// 売上明細の CSV。基幹の売上データを、ほかのシステムや連携ツールへ渡すために、売上日の期間で1明細を1行にして出す。
/// </summary>
/// <param name="db">データベース。</param>
public sealed class SalesDetailCsvService(IAppDbContext db)
{
    /// <summary>CSV の列の見出し。連携ツール（tools/sales-sender）が同じ見出しを読むので、変えるときは両方を直す。</summary>
    public static readonly IReadOnlyList<string> Header =
    [
        "伝票番号", "行番号", "売上日", "得意先コード", "得意先名", "商品コード", "商品名",
        "数量", "単位", "単価", "金額（税抜）", "税区分", "税率", "消費税調整額", "赤伝", "単価の基準", "基準の金額", "元伝票番号",
    ];

    /// <summary>
    /// 売上明細を CSV にする。売上を計上した伝票だけを出す（未検収・出荷取消は含めない）。
    /// 赤伝の明細は数量と金額がマイナスなので、合計すると取り消された売上は0になる。
    /// 「元伝票番号」は、赤伝の行は取り消した元の伝票の番号、赤伝でない行は、返品・調整の行に指定した元の伝票の番号（なければ空）。
    /// </summary>
    /// <param name="from">売上日の開始。</param>
    /// <param name="to">売上日の終了。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>CSV の中身（BOM 付き UTF-8）。</returns>
    public async Task<byte[]> CreateAsync(DateOnly from, DateOnly to, CancellationToken ct = default)
    {
        if (from > to)
        {
            throw new DomainException("期間の開始日は、終了日以前にしてください。");
        }

        var slips = await db.SalesSlips.AsNoTracking()
            .Where(s => s.SalesDate >= from && s.SalesDate <= to)
            .Include(s => s.Lines).Include(s => s.Taxes)
            .OrderBy(s => s.SalesDate).ThenBy(s => s.SlipNumber)
            .ToListAsync(ct);

        // 得意先は、コードと名称の列、商品は、コードの列だけを全件読む（Id の一覧を IN 句で渡さない。
        // 伝票に EXISTS でつないで絞るより、マスタを読むほうが読み取りが少ない。04-database.md の「名称の引き当て」を参照）。
        var customers = (await db.Customers.AsNoTracking().Select(c => new { c.Id, c.Code, c.Name }).ToListAsync(ct))
            .ToDictionary(c => c.Id, c => new { c.Code, c.Name });
        var productCodes = (await db.Products.AsNoTracking().Select(p => new { p.Id, p.Code }).ToListAsync(ct))
            .ToDictionary(p => p.Id, p => p.Code);

        // 赤伝が取り消した元の伝票の番号（期間の外の伝票もあるので、赤伝から EXISTS でつないで読む。Id の一覧を IN 句で渡さない）。
        var originals = (await db.SalesSlips.AsNoTracking()
                .Where(o => db.SalesSlips.Any(r => r.ReversalOfId == o.Id && r.SalesDate >= from && r.SalesDate <= to))
                .Select(o => new { o.Id, o.SlipNumber })
                .ToListAsync(ct))
            .ToDictionary(o => o.Id, o => o.SlipNumber);

        var rows = slips.SelectMany(slip => slip.Lines.OrderBy(l => l.LineNo).Select(line => (string[])
        [
            Csv.Text(slip.SlipNumber), line.LineNo.ToString(CultureInfo.InvariantCulture), Csv.IsoDate(slip.SalesDate!.Value),
            Csv.Text(customers[slip.CustomerId].Code), Csv.Text(customers[slip.CustomerId].Name),
            Csv.Text(line.ProductId is { } id ? productCodes.GetValueOrDefault(id, string.Empty) : string.Empty),
            Csv.Text(line.ProductName),
            Csv.Number(line.Quantity), Csv.Text(line.Unit), Csv.Number(line.UnitPrice), Csv.Number(line.NetAmount),
            Csv.Text(line.TaxCategory.ToString()),
            // 税率は、伝票に計上した時点の値（後から税率表が変わっても変わらない）。
            Csv.Number(slip.Taxes.FirstOrDefault(t => t.TaxCategory == line.TaxCategory)?.TaxRate ?? 0m),
            Csv.Number(line.TaxDelta),
            slip.ReversalOfId is null ? "0" : "1",
            line.IsTaxInclusive ? "税込" : "税抜", Csv.Number(line.Amount),
            Csv.Text(slip.ReversalOfId is { } reversed ? originals.GetValueOrDefault(reversed, string.Empty) : line.RelatedSlipNumber ?? string.Empty),
        ]));
        return Csv.Write(new[] { (IEnumerable<string>)Header }.Concat(rows));
    }

}
