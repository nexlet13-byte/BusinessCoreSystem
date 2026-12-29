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
/// <param name="inventory">在庫と売上伝票のつなぎ（在庫管理の商品の確認）。</param>
public sealed class DirectSaleService(
    IAppDbContext db, IDocumentNumberGenerator numbers, TimeProvider timeProvider, LineSpecBuilder lineSpecs,
    ICurrentUser currentUser, SubmissionGuard submissions, SalesPosting posting, SalesInventoryService inventory)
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

    /// <summary>会社マスタに登録した、在庫を動かす倉庫の初期値（なければ null）。</summary>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>倉庫の Id。</returns>
    public Task<int?> DefaultWarehouseIdAsync(CancellationToken ct = default) => inventory.DefaultWarehouseIdAsync(ct);

    /// <summary>直接売上の入力中の合計（画面のプレビュー用）。</summary>
    /// <param name="input">入力内容。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>合計と税額。</returns>
    public async Task<SalesOrderTotals> PreviewDirectAsync(DirectSaleInput input, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        var customer = await db.Customers.AsNoTracking().FirstOrDefaultAsync(c => c.Id == input.CustomerId, ct);
        var settings = await SettingsForAsync(customer, ct);
        var lines = await lineSpecs.PreviewAsync(
            input.Lines, Domain.Masters.SlipKind.Sales, [], settings.AmountRounding, input.SalesDate ?? timeProvider.Today(),
            new ExportTrade(input.IsExportTrade ?? customer?.IsExportTrade ?? false), ct);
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
    /// 売上の担当者と部署を決める。指定があればその社員（在籍中だけ。部署は社員の部署）、なければ調整の元伝票の担当者と部署（そのまま。
    /// 担当者なしの元伝票なら担当者なし）、得意先の営業担当者、入力した人の社員の順。
    /// 元伝票の担当者が複数に割れるときは断る。得意先の営業担当者が退職している場合は、マイナスだけの伝票（返品・値引きなど）に限って引き継ぎ、
    /// それ以外は入力した人にする（退職者の売上や、納品書の担当者印にしないため）。
    /// </summary>
    /// <param name="input">入力内容。</param>
    /// <param name="customer">得意先。</param>
    /// <param name="relatedSlipNumbers">調整の元伝票番号。</param>
    /// <param name="negativeOnly">マイナスだけの伝票か（返品・値引き・割戻し・マイナスの調整だけ）。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>担当者の社員の Id と部署の Id（決まらなければ null）。</returns>
    private async Task<(int? StaffId, int? DepartmentId)> ResolveStaffAsync(
        DirectSaleInput input, Domain.Masters.Customer customer, IEnumerable<string?> relatedSlipNumbers, bool negativeOnly, CancellationToken ct)
    {
        if (input.StaffEmployeeId is { } chosen)
        {
            var employee = await db.Employees.AsNoTracking().FirstOrDefaultAsync(e => e.Id == chosen && e.IsActive, ct)
                ?? throw new DomainException("選択した担当者は使えません。");
            return (employee.Id, employee.DepartmentId);
        }

        // 元伝票があれば、その担当者と部署を、登録した時点の値のまま引き継ぐ（異動や退職があっても、元の売上の担当者・部署の分から引く）。
        var numbers = relatedSlipNumbers.OfType<string>().Distinct().ToList();
        if (numbers.Count > 0)
        {
            var owners = (await db.SalesSlips.AsNoTracking()
                .Where(s => numbers.Contains(s.SlipNumber))
                .Select(s => new { s.StaffEmployeeId, s.DepartmentId }).ToListAsync(ct))
                .Distinct().ToList();
            if (owners.Count > 1)
            {
                throw new DomainException("元伝票の担当者が違います。担当者を選ぶか、伝票を分けて登録してください。");
            }

            if (owners.Count == 1)
            {
                return (owners[0].StaffEmployeeId, owners[0].DepartmentId);
            }
        }

        if (customer.StaffEmployeeId is { } owner
            && await db.Employees.AsNoTracking().FirstOrDefaultAsync(e => e.Id == owner && (e.IsActive || negativeOnly), ct) is { } own)
        {
            return (own.Id, own.DepartmentId);
        }

        var me = await db.Employees.AsNoTracking()
            .FirstOrDefaultAsync(e => e.UserName == currentUser.UserName && e.IsActive, ct);
        return (me?.Id, me?.DepartmentId);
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

    /// <summary>
    /// 直接売上を登録して、売上日で計上する。在庫管理の商品は、登録と同じトランザクションで在庫を動かし、売上原価を決める
    /// （売上は払出、サンプルは払出して見本品費、返品は在庫に戻す。廃棄を選んだ返品は在庫も原価も動かさない）。
    /// </summary>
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

        string? slipNumber = null;
        SalesSlip? saved = null;

        // 在庫の動き・売上原価の仕訳・伝票を、1つのトランザクションで保存する（再試行のときは、全体をやり直す）。
        return await submissions.SaveAsync(
            async () => await db.ExecuteInTransactionAsync(
                async token =>
                {
                    saved = await BuildAndAddAsync(input, number => slipNumber = number, token);
                    return 0;
                },
                async token => slipNumber is not null && await db.SalesSlips.AnyAsync(s => s.SlipNumber == slipNumber, token),
                ct),
            input.SubmissionToken, SubmissionKind.SalesSlip, () => saved!.Id, ct);
    }

    /// <summary>直接売上の伝票を作り、在庫を動かし、計上して、保存まで行う（トランザクションの中で呼ぶ）。</summary>
    /// <param name="input">入力内容。</param>
    /// <param name="numberAssigned">伝票番号を採番したときに呼ぶ処理（コミット済みかの確認に使う）。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>保存した伝票。</returns>
    private async Task<SalesSlip> BuildAndAddAsync(DirectSaleInput input, Action<string> numberAssigned, CancellationToken ct)
    {
        var customer = await db.Customers.AsNoTracking().FirstOrDefaultAsync(c => c.Id == input.CustomerId, ct);
        if (customer is null)
        {
            throw new DomainException("選択した得意先は使えません。");
        }

        var date = input.SalesDate ?? throw new DomainException("売上日を入力してください。");
        var isExportTrade = input.IsExportTrade ?? customer.IsExportTrade;
        var specs = await lineSpecs.BuildAsync(input.Lines, Domain.Masters.SlipKind.Sales, [], new ExportTrade(isExportTrade), ct);

        // 取引をやめた（無効な）得意先には、新しい売上は登録できないが、取引後の返品や値引きは処理できるようにする。
        var negativeOnly = specs.All(s => s.Behavior.IsNegative() || (s.Behavior.IsAdjustment() && s.Amount < 0));
        if (!customer.IsActive && !negativeOnly)
        {
            throw new DomainException($"「{customer.Name}」は無効な得意先です。返品・値引き・割戻しと、マイナスの調整だけ登録できます。");
        }

        var billingId = await BillingIdForAsync(customer, specs.Select(s => s.RelatedSlipNumber), ct);
        await CheckRelatedSlipsAsync(specs.Select(s => s.RelatedSlipNumber), billingId, ct);
        var (staffId, departmentId) = await ResolveStaffAsync(input, customer, specs.Select(s => s.RelatedSlipNumber), negativeOnly, ct);

        var number = await numbers.NextAsync(DocumentType.SalesSlip, ct);
        numberAssigned(number);
        var slip = SalesSlip.Direct(
            number, customer.Id, billingId, date,
            await SettingsForAsync(customer, ct, ownSettings: billingId == customer.Id), specs, staffId, departmentId, SalesPosting.Entered(input.TaxAdjustments), input.Note,
            input.BillingDate, isExportTrade);
        SalesPosting.CheckBillingDate(input.BillingDate, date);

        // 在庫管理の商品は、売上日に在庫を動かして、行の原価を決める。行番号は、入力の行の順（明細の行番号と同じ）。
        await inventory.IssueAsync(slip, input.WarehouseId, date, line => input.Lines[line.LineNo - 1].ReturnToStock, ct);
        await posting.PostAsync(slip, date, ct);

        await posting.RecordPrintSnapshotAsync(slip, ct);
        db.SalesSlips.Add(slip);
        submissions.Record(input.SubmissionToken, SubmissionKind.SalesSlip, slip.SlipNumber);
        await posting.SaveAsync(ct);
        return slip;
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
