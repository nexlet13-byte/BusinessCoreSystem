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
        "数量", "単位", "単価", "金額（税抜）", "税区分", "税率", "消費税調整額", "赤伝",
    ];

    /// <summary>
    /// 売上明細を CSV にする。売上を計上した伝票だけを出す（未検収・出荷取消は含めない）。
    /// 赤伝の明細は数量と金額がマイナスなので、合計すると取り消された売上は0になる。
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
            .Include(s => s.Lines).Include(s => s.Taxes)
            .Where(s => s.SalesDate >= from && s.SalesDate <= to)
            .OrderBy(s => s.SalesDate).ThenBy(s => s.SlipNumber)
            .ToListAsync(ct);

        var customerIds = slips.Select(s => s.CustomerId).Distinct().ToList();
        var customers = await db.Customers.AsNoTracking()
            .Where(c => customerIds.Contains(c.Id))
            .ToDictionaryAsync(c => c.Id, c => new { c.Code, c.Name }, ct);
        var productIds = slips.SelectMany(s => s.Lines).Select(l => l.ProductId).OfType<int>().Distinct().ToList();
        var productCodes = await db.Products.AsNoTracking()
            .Where(p => productIds.Contains(p.Id))
            .ToDictionaryAsync(p => p.Id, p => p.Code, ct);

        var rows = slips.SelectMany(slip => slip.Lines.OrderBy(l => l.LineNo).Select(line => (string[])
        [
            Csv.Text(slip.SlipNumber), line.LineNo.ToString(CultureInfo.InvariantCulture), Date(slip.SalesDate!.Value),
            Csv.Text(customers[slip.CustomerId].Code), Csv.Text(customers[slip.CustomerId].Name),
            Csv.Text(line.ProductId is { } id ? productCodes.GetValueOrDefault(id, string.Empty) : string.Empty),
            Csv.Text(line.ProductName),
            Number(line.Quantity), Csv.Text(line.Unit), Number(line.UnitPrice), Number(line.Amount),
            Csv.Text(line.TaxCategory.ToString()),
            // 税率は、伝票に計上した時点の値（後から税率表が変わっても変わらない）。
            Number(slip.Taxes.FirstOrDefault(t => t.TaxCategory == line.TaxCategory)?.TaxRate ?? 0m),
            Number(line.TaxDelta),
            slip.ReversalOfId is null ? "0" : "1",
        ]));
        return Csv.Write(new[] { (IEnumerable<string>)Header }.Concat(rows));
    }

    /// <summary>CSV に書く日付。</summary>
    /// <param name="date">日付。</param>
    /// <returns>yyyy-MM-dd の文字列（連携ツールが読みやすい形式）。</returns>
    private static string Date(DateOnly date) => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    /// <summary>CSV に書く数値（区切り記号を付けない）。</summary>
    /// <param name="value">数値。</param>
    /// <returns>数値の文字列。</returns>
    private static string Number(decimal value) => value.ToString("0.####", CultureInfo.InvariantCulture);
}
