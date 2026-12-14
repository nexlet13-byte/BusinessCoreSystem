using BusinessCore.Application.Abstractions;
using BusinessCore.Domain.Masters;
using BusinessCore.Domain.Sales;
using Microsoft.EntityFrameworkCore;

namespace BusinessCore.Application.Reports;

/// <summary>今のマスタから、帳票に印字する内容を作る。</summary>
/// <param name="db">データベース。</param>
public sealed class PrintSnapshotFactory(IAppDbContext db)
{
    /// <summary>納品書に印字する内容を作る。</summary>
    /// <param name="slip">出荷・売上伝票。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>印字する内容。会社の情報が未登録なら null。</returns>
    public async Task<PrintSnapshot?> ForSlipAsync(SalesSlip slip, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(slip);
        var staff = await db.Employees.AsNoTracking().FirstOrDefaultAsync(e => e.Id == slip.StaffEmployeeId, ct);
        var productIds = slip.Lines.Select(l => l.ProductId).OfType<int>().ToList();
        var codes = await db.Products.Where(p => productIds.Contains(p.Id)).ToDictionaryAsync(p => p.Id, p => p.Code, ct);
        return await CreateAsync(slip.CustomerId, staff, new Dictionary<int, string>(), codes, ct);
    }

    /// <summary>請求書に印字する内容を作る。担当者は、請求書を作った社員。</summary>
    /// <param name="customerId">請求先の得意先の Id。</param>
    /// <param name="createdBy">請求書を作ったユーザー名。</param>
    /// <param name="slips">請求書に載せる売上伝票。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>印字する内容。会社の情報が未登録なら null。</returns>
    public async Task<PrintSnapshot?> ForInvoiceAsync(
        int customerId, string? createdBy, IReadOnlyList<SalesSlip> slips, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(slips);
        var staff = await db.Employees.AsNoTracking().FirstOrDefaultAsync(e => e.UserName == createdBy, ct);
        var customerIds = slips.Select(s => s.CustomerId).Where(id => id != customerId).Distinct().ToList();
        var names = await db.Customers.Where(c => customerIds.Contains(c.Id)).ToDictionaryAsync(c => c.Id, c => c.Name, ct);
        return await CreateAsync(customerId, staff, names, new Dictionary<int, string>(), ct);
    }

    /// <summary>会社・得意先・担当者の今の内容をまとめる。</summary>
    /// <param name="customerId">宛先の得意先の Id。</param>
    /// <param name="staff">担当する社員。</param>
    /// <param name="customerNames">請求先と違う得意先の名称。</param>
    /// <param name="productCodes">商品コード。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>印字する内容。会社の情報が未登録なら null。</returns>
    private async Task<PrintSnapshot?> CreateAsync(
        int customerId, Employee? staff, IReadOnlyDictionary<int, string> customerNames,
        IReadOnlyDictionary<int, string> productCodes, CancellationToken ct)
    {
        var company = await db.CompanyProfiles.AsNoTracking().OrderBy(p => p.Id).FirstOrDefaultAsync(ct);
        if (company is null)
        {
            return null;
        }

        var customer = await db.Customers.AsNoTracking().SingleAsync(c => c.Id == customerId, ct);
        var representative = string.Join('　', new[] { company.RepresentativeTitle, company.RepresentativeName }
            .Where(v => !string.IsNullOrWhiteSpace(v)));
        var staffBox = (customer.SealLayout ?? company.SealLayout) == ReportSealLayout.WithStaffSeal;

        return new PrintSnapshot(
            new DeliveryNoteIssuer(
                company.Name, company.InvoiceRegistrationNumber, representative.Length == 0 ? null : representative,
                company.PostalCode, company.Address, company.Address2, company.Phone, company.Fax),
            company.BankAccount,
            customer.Code, customer.Name, customer.Honorific, customer.PostalCode, customer.Address,
            staff?.Name, staffBox, company.SealImageId, staffBox ? staff?.SealImageId : null,
            customerNames, productCodes);
    }
}
