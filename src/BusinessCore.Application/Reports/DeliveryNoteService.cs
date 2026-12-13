using BusinessCore.Application.Abstractions;
using BusinessCore.Application.Common;
using BusinessCore.Domain.Common;
using BusinessCore.Domain.Masters;
using BusinessCore.Domain.Sales;
using BusinessCore.Domain.Tax;
using Microsoft.EntityFrameworkCore;

namespace BusinessCore.Application.Reports;

/// <summary>作成した帳票のファイル。</summary>
/// <param name="FileName">ファイル名。</param>
/// <param name="Content">ファイルの内容。</param>
public sealed record ReportFile(string FileName, byte[] Content);

/// <summary>
/// 納品書の発行。金額と税額は伝票に保存した値を使う。会社と得意先の名称・住所は現在のマスタを印字する。
/// </summary>
/// <param name="db">データベース。</param>
/// <param name="renderer">PDF の描画。</param>
public sealed class DeliveryNoteService(IAppDbContext db, IDeliveryNoteRenderer renderer)
{
    /// <summary>赤伝と、取り消した伝票の納品書は出さない。</summary>
    /// <param name="slip">出荷・売上伝票。</param>
    /// <returns>発行できるなら true。</returns>
    public static bool CanIssue(SalesSlip slip)
    {
        ArgumentNullException.ThrowIfNull(slip);
        return !slip.IsReversal && slip.Status is SalesSlipStatus.Posted or SalesSlipStatus.AwaitingAcceptance;
    }

    /// <summary>納品書の PDF を作る。</summary>
    /// <param name="salesSlipId">伝票の Id。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>PDF のファイル。</returns>
    public async Task<ReportFile> CreateAsync(int salesSlipId, CancellationToken ct = default)
    {
        var model = await BuildAsync(salesSlipId, ct);
        return new ReportFile($"{model.SlipNumber}.pdf", renderer.Render(model));
    }

    /// <summary>納品書に印字する内容を組み立てる。</summary>
    /// <param name="salesSlipId">伝票の Id。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>納品書の内容。</returns>
    public async Task<DeliveryNoteModel> BuildAsync(int salesSlipId, CancellationToken ct = default)
    {
        var slip = await db.SalesSlips.AsNoTracking()
            .Include(s => s.Lines).Include(s => s.Taxes)
            .SingleOrDefaultAsync(s => s.Id == salesSlipId, ct)
            ?? throw NotFoundException.For<SalesSlip>(salesSlipId);
        if (!CanIssue(slip))
        {
            throw new DomainException("赤伝や取り消した伝票の納品書は発行できません。");
        }

        var company = await db.CompanyProfiles.AsNoTracking().OrderBy(p => p.Id).FirstOrDefaultAsync(ct)
            ?? throw new DomainException("先に会社の情報を登録してください。");
        var customer = await db.Customers.AsNoTracking().SingleAsync(c => c.Id == slip.CustomerId, ct);
        var orderNumber = await db.SalesOrders.Where(o => o.Id == slip.SalesOrderId).Select(o => o.OrderNumber).FirstOrDefaultAsync(ct)
            ?? string.Empty;
        var staff = await db.Employees.AsNoTracking().FirstOrDefaultAsync(e => e.Id == slip.StaffEmployeeId, ct);
        var productIds = slip.Lines.Select(l => l.ProductId).OfType<int>().ToList();
        var codes = await db.Products.Where(p => productIds.Contains(p.Id)).ToDictionaryAsync(p => p.Id, p => p.Code, ct);

        var qualified = slip.TaxUnit == TaxCalculationUnit.Slip;
        var staffBox = (customer.SealLayout ?? company.SealLayout) == ReportSealLayout.WithStaffSeal;
        var representative = string.Join('　', new[] { company.RepresentativeTitle, company.RepresentativeName }
            .Where(v => !string.IsNullOrWhiteSpace(v)));

        return new DeliveryNoteModel(
            slip.SlipNumber, orderNumber, slip.DeliveryDate,
            customer.Code, customer.Name, customer.Honorific, customer.PostalCode, customer.Address,
            slip.DeliveryName, slip.DeliveryPostalCode, slip.DeliveryAddress, slip.DeliveryPhone,
            new DeliveryNoteIssuer(
                company.Name, qualified ? company.InvoiceRegistrationNumber : null,
                representative.Length == 0 ? null : representative,
                company.PostalCode, company.Address, company.Address2, company.Phone, company.Fax),
            staff?.Name, slip.Note,
            slip.Lines.OrderBy(l => l.LineNo)
                .Select(l => ReportLines.From(l, codes.GetValueOrDefault(l.ProductId ?? 0, string.Empty)))
                .ToList(),
            slip.Taxes.OrderByDescending(t => t.TaxRate)
                .Select(t => new DeliveryNoteTax(new TaxRate(t.TaxCategory, t.TaxRate).Label, t.AmountExcludingTax, t.TaxAmount))
                .ToList(),
            slip.AmountExcludingTax, slip.TaxAmount, qualified,
            new DeliveryNoteSeals(
                await SealAsync(company.SealImageId, ct),
                staffBox,
                staffBox ? await SealAsync(staff?.SealImageId, ct) : null));
    }

    /// <summary>印影の画像を読み込む。</summary>
    /// <param name="imageId">画像の Id（なければ null）。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>画像のバイト列（なければ null）。</returns>
    private async Task<byte[]?> SealAsync(int? imageId, CancellationToken ct)
        => imageId is null
            ? null
            : await db.SealImages.AsNoTracking().Where(i => i.Id == imageId).Select(i => i.Content).FirstOrDefaultAsync(ct);
}
