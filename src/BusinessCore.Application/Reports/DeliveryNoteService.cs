using BusinessCore.Application.Abstractions;
using BusinessCore.Application.Common;
using BusinessCore.Domain.Common;
using BusinessCore.Domain.Sales;
using BusinessCore.Domain.Tax;
using Microsoft.EntityFrameworkCore;

namespace BusinessCore.Application.Reports;

/// <summary>作成した帳票のファイル。</summary>
/// <param name="FileName">ファイル名。</param>
/// <param name="Content">ファイルの内容。</param>
public sealed record ReportFile(string FileName, byte[] Content);

/// <summary>
/// 納品書の発行。金額と税額は伝票に保存した値を使う。会社と得意先の名称・住所などは出荷した時点の内容を印字する。
/// </summary>
/// <param name="db">データベース。</param>
/// <param name="renderer">PDF の描画。</param>
/// <param name="prints">印字するマスタの内容。</param>
public sealed class DeliveryNoteService(IAppDbContext db, IDeliveryNoteRenderer renderer, PrintSnapshotFactory prints)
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

        // 出荷した時点の内容を印字する。保存していない伝票（この機能より前の登録）は、今のマスタを使う。
        var print = PrintSnapshot.Parse(slip.PrintSnapshot) ?? await prints.ForSlipAsync(slip, ct)
            ?? throw new DomainException("先に会社の情報を登録してください。");
        var orderNumber = await db.SalesOrders.Where(o => o.Id == slip.SalesOrderId).Select(o => o.OrderNumber).FirstOrDefaultAsync(ct)
            ?? string.Empty;

        var qualified = slip.TaxUnit == TaxCalculationUnit.Slip;

        return new DeliveryNoteModel(
            slip.SlipNumber, orderNumber, slip.DeliveryDate,
            print.CustomerCode, print.CustomerName, print.Honorific, print.CustomerPostalCode, print.CustomerAddress,
            slip.DeliveryName, slip.DeliveryPostalCode, slip.DeliveryAddress, slip.DeliveryPhone,
            qualified ? print.Issuer : print.Issuer with { RegistrationNumber = null },
            print.StaffName, slip.Note,
            slip.Lines.OrderBy(l => l.LineNo)
                .Select(l => ReportLines.From(l, print.ProductCodes.GetValueOrDefault(l.ProductId ?? 0, string.Empty)))
                .ToList(),
            slip.Taxes.OrderByDescending(t => t.TaxRate).ThenBy(t => t.TaxCategory)
                .Select(t => new DeliveryNoteTax(new TaxRate(t.TaxCategory, t.TaxRate).Label, t.AmountExcludingTax, t.TaxAmount, t.TaxCategory.IsTaxable()))
                .ToList(),
            slip.AmountExcludingTax, slip.TaxAmount, qualified,
            new DeliveryNoteSeals(
                await SealAsync(print.CompanySealImageId, ct), print.StaffBox, await SealAsync(print.StaffSealImageId, ct)));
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
