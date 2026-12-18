using BusinessCore.Application.Abstractions;
using BusinessCore.Application.Billing;
using BusinessCore.Application.Accounting;
using BusinessCore.Application.Common;
using BusinessCore.Application.Lookup;
using BusinessCore.Application.Reports;
using BusinessCore.Domain.Accounting;
using BusinessCore.Domain.Common;
using BusinessCore.Domain.Masters;
using BusinessCore.Domain.Sales;
using BusinessCore.Domain.Tax;
using Microsoft.EntityFrameworkCore;

namespace BusinessCore.Application.Sales;

/// <summary>
/// 受注を通さない直接売上の入力・プレビュー・登録。登録と同時に売上日で計上する。
/// </summary>
/// <param name="db">データベース。</param>
/// <param name="numbers">伝票番号の採番。</param>
/// <param name="timeProvider">現在時刻の提供元。</param>
/// <param name="lineSpecs">明細の組み立て。</param>
/// <param name="currentUser">ログイン中のユーザー。</param>
/// <param name="submissions">二重登録の防止。</param>
/// <param name="posting">売上の計上と保存の共通処理。</param>
public sealed class DirectSaleService(
    IAppDbContext db, IDocumentNumberGenerator numbers, TimeProvider timeProvider, LineSpecBuilder lineSpecs,
    ICurrentUser currentUser, SubmissionGuard submissions, SalesPosting posting)
{
    /// <summary>直接売上で選べる区分を返す。</summary>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>区分の一覧。</returns>
    public Task<IReadOnlyList<Domain.Masters.LineCategory>> LineCategoriesAsync(CancellationToken ct = default)
        => lineSpecs.CategoriesAsync(Domain.Masters.SlipKind.Sales, ct);

    /// <summary>直接売上の画面の初期値を作る。</summary>
    /// <returns>入力内容。</returns>
    public DirectSaleInput NewDirectInput()
        => new() { SalesDate = timeProvider.Today(), Lines = [new SalesOrderLineInput()] };

    /// <summary>直接売上の入力中の合計（画面のプレビュー用）。</summary>
    /// <param name="input">入力内容。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>合計と税額。</returns>
    public async Task<SalesOrderTotals> PreviewDirectAsync(DirectSaleInput input, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        var settings = await SettingsForAsync(await db.Customers.AsNoTracking().FirstOrDefaultAsync(c => c.Id == input.CustomerId, ct), ct);
        var lines = await lineSpecs.PreviewAsync(
            input.Lines, Domain.Masters.SlipKind.Sales, [], settings.AmountRounding, input.SalesDate ?? timeProvider.Today(), ct);
        var deltas = await lineSpecs.TaxDeltasAsync(input.Lines, Domain.Masters.SlipKind.Sales, ct);
        return new SalesOrderTotals(SalesTax.Calculate(lines, settings, SalesPosting.Entered(input.TaxAdjustments), deltas), settings);
    }

    /// <summary>
    /// 直接売上の請求先。ふつうは得意先の請求先。ただし、請求先を付ける前に得意先自身へ請求した伝票だけを元伝票に指定した調整で、
    /// 得意先がまだ請求先として残高を持っている間は、得意先自身にする（調整が元の伝票と同じ売掛金に入るように）。
    /// </summary>
    /// <param name="customer">得意先。</param>
    /// <param name="relatedSlipNumbers">調整の元の伝票番号。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>請求先の得意先の Id。</returns>
    private async Task<int> BillingIdForAsync(Domain.Masters.Customer customer, IEnumerable<string?> relatedSlipNumbers, CancellationToken ct)
    {
        var normal = customer.BillingCustomerId ?? customer.Id;
        var numbers = relatedSlipNumbers.OfType<string>().Distinct().ToList();
        if (normal == customer.Id || numbers.Count == 0)
        {
            return normal;
        }

        var own = await db.SalesSlips.CountAsync(s => numbers.Contains(s.SlipNumber) && s.BillingCustomerId == customer.Id, ct);
        return own == numbers.Count && await BillingCustomers.IsBillingCustomerAsync(db, customer.Id, ct) ? customer.Id : normal;
    }

    /// <summary>
    /// 売上の担当者を決める。指定があればその社員（在籍中だけ）、なければ調整の元伝票の担当者、得意先の営業担当者、
    /// 入力した人の社員の順。元伝票と営業担当者は、すでに退職していても引き継ぐ。
    /// </summary>
    /// <param name="input">入力内容。</param>
    /// <param name="customer">得意先。</param>
    /// <param name="relatedSlipNumbers">調整の元伝票番号。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>担当者の社員（決まらなければ null）。</returns>
    private async Task<Domain.Masters.Employee?> ResolveStaffAsync(
        DirectSaleInput input, Domain.Masters.Customer customer, IEnumerable<string?> relatedSlipNumbers, CancellationToken ct)
    {
        if (input.StaffEmployeeId is { } chosen)
        {
            return await db.Employees.AsNoTracking().FirstOrDefaultAsync(e => e.Id == chosen && e.IsActive, ct)
                ?? throw new DomainException("選択した担当者は使えません。");
        }

        var numbers = relatedSlipNumbers.OfType<string>().Distinct().ToList();
        var related = numbers.Count == 0
            ? null
            : await db.SalesSlips.AsNoTracking()
                .Where(s => numbers.Contains(s.SlipNumber) && s.StaffEmployeeId != null)
                .OrderBy(s => s.SlipNumber).Select(s => s.StaffEmployeeId).FirstOrDefaultAsync(ct);
        if ((related ?? customer.StaffEmployeeId) is { } inherited)
        {
            return await db.Employees.AsNoTracking().FirstOrDefaultAsync(e => e.Id == inherited, ct);
        }

        return await db.Employees.AsNoTracking()
            .FirstOrDefaultAsync(e => e.UserName == currentUser.UserName && e.IsActive, ct);
    }

    /// <summary>調整の行の元伝票番号は、同じ請求先の伝票だけを指定できる。</summary>
    /// <param name="slipNumbers">元伝票番号。</param>
    /// <param name="billingCustomerId">請求先の Id。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>非同期の処理。</returns>
    private async Task CheckRelatedSlipsAsync(IEnumerable<string?> slipNumbers, int billingCustomerId, CancellationToken ct)
    {
        foreach (var number in slipNumbers.OfType<string>().Distinct())
        {
            if (!await db.SalesSlips.AnyAsync(s => s.SlipNumber == number && s.BillingCustomerId == billingCustomerId, ct))
            {
                throw new DomainException($"元伝票番号「{number}」は、この請求先の伝票にありません。");
            }
        }
    }

    /// <summary>直接売上を登録して、売上日で計上する。</summary>
    /// <param name="input">入力内容。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>伝票の Id。</returns>
    public async Task<int> CreateDirectAsync(DirectSaleInput input, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        if (await submissions.FindAsync(input.SubmissionToken, SubmissionKind.SalesSlip, ct) is { } existing)
        {
            return existing;
        }

        var customer = await db.Customers.AsNoTracking().FirstOrDefaultAsync(c => c.Id == input.CustomerId, ct);
        if (customer is null)
        {
            throw new DomainException("選択した得意先は使えません。");
        }

        var date = input.SalesDate ?? throw new DomainException("売上日を入力してください。");
        var specs = await lineSpecs.BuildAsync(input.Lines, Domain.Masters.SlipKind.Sales, [], ct);
        // 取引をやめた（無効な）得意先には、新しい売上は登録できないが、取引後の返品や値引きは処理できるようにする。
        if (!customer.IsActive && !specs.All(s => s.Behavior.IsNegative() || (s.Behavior.IsAdjustment() && s.Amount < 0)))
        {
            throw new DomainException($"「{customer.Name}」は無効な得意先です。返品・値引き・割戻しと、マイナスの調整だけ登録できます。");
        }

        var staff = await ResolveStaffAsync(input, customer, specs.Select(s => s.RelatedSlipNumber), ct);
        var billingId = await BillingIdForAsync(customer, specs.Select(s => s.RelatedSlipNumber), ct);
        await CheckRelatedSlipsAsync(specs.Select(s => s.RelatedSlipNumber), billingId, ct);

        var slip = SalesSlip.Direct(
            await numbers.NextAsync(DocumentType.SalesSlip, ct), customer.Id, billingId, date,
            await SettingsForAsync(customer, ct, ownSettings: billingId == customer.Id), specs, staff?.Id, staff?.DepartmentId, SalesPosting.Entered(input.TaxAdjustments), input.Note,
            input.BillingDate);
        SalesPosting.CheckBillingDate(input.BillingDate, date);
        await posting.PostAsync(slip, date, ct);

        await posting.RecordPrintSnapshotAsync(slip, ct);
        db.SalesSlips.Add(slip);
        submissions.Record(input.SubmissionToken, SubmissionKind.SalesSlip, slip.SlipNumber);
        return await submissions.SaveAsync(
            () => db.SaveChangesAsync(ct), input.SubmissionToken, SubmissionKind.SalesSlip, () => slip.Id, ct);
    }

    /// <summary>得意先に請求先があれば請求先の設定、なければ得意先と会社の設定。</summary>
    /// <param name="customer">得意先（未選択は null）。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <param name="ownSettings">true なら請求先の設定を使わず、得意先自身の設定にする。</param>
    /// <returns>税と端数処理の設定。</returns>
    private async Task<Domain.Masters.TradeSettings> SettingsForAsync(
        Domain.Masters.Customer? customer, CancellationToken ct, bool ownSettings = false)
    {
        var company = await db.CompanyProfiles.AsNoTracking().OrderBy(p => p.Id).FirstOrDefaultAsync(ct);
        var billing = !ownSettings && customer?.BillingCustomerId is { } billingId
            ? await db.Customers.AsNoTracking().SingleAsync(c => c.Id == billingId, ct)
            : customer;
        return Domain.Masters.TradeSettings.Resolve(company, billing);
    }
}
