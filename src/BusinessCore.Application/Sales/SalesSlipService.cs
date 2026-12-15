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
/// 出荷・売上の登録と取消。1つの操作（受注残の更新、伝票、仕訳）は1回の保存でまとめて反映する。
/// </summary>
/// <param name="db">データベース。</param>
/// <param name="numbers">伝票番号の採番。</param>
/// <param name="timeProvider">現在時刻の提供元。</param>
/// <param name="journals">仕訳の照会。</param>
/// <param name="lineSpecs">明細の組み立て。</param>
/// <param name="currentUser">ログイン中のユーザー。</param>
/// <param name="submissions">二重登録の防止。</param>
/// <param name="prints">印字するマスタの内容。</param>
public sealed class SalesSlipService(
    IAppDbContext db, IDocumentNumberGenerator numbers, TimeProvider timeProvider, JournalService journals,
    LineSpecBuilder lineSpecs, ICurrentUser currentUser, SubmissionGuard submissions, PrintSnapshotFactory prints)
{
    /// <summary>出荷・売上伝票を検索する。</summary>
    /// <param name="search">検索条件。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>一覧の1ページ分。</returns>
    public Task<PagedResult<SalesSlipListItem>> SearchAsync(SalesSlipSearch search, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(search);

        // 直接売上には受注がないので、受注は外部結合にする。
        var query =
            from s in db.SalesSlips.AsNoTracking()
            join o in db.SalesOrders on s.SalesOrderId equals (int?)o.Id into orders
            from o in orders.DefaultIfEmpty()
            join c in db.Customers on s.CustomerId equals c.Id
            select new { Slip = s, Order = o, Customer = c };

        var slipNumber = MasterLookupService.NormalizeCode(search.SlipNumber);
        if (slipNumber.Length > 0)
        {
            query = query.Where(x => x.Slip.SlipNumber.Contains(slipNumber));
        }

        var orderNumber = MasterLookupService.NormalizeCode(search.OrderNumber);
        if (orderNumber.Length > 0)
        {
            query = query.Where(x => x.Order != null && x.Order.OrderNumber.Contains(orderNumber));
        }

        var customerCode = MasterLookupService.NormalizeCode(search.CustomerCode);
        if (customerCode.Length > 0)
        {
            query = query.Where(x => x.Customer.Code == customerCode);
        }

        if (search.Status is { } status)
        {
            query = query.Where(x => x.Slip.Status == status);
        }

        if (search.From is { } from)
        {
            query = query.Where(x => x.Slip.ShipmentDate >= from);
        }

        if (search.To is { } to)
        {
            query = query.Where(x => x.Slip.ShipmentDate <= to);
        }

        return query
            .OrderByDescending(x => x.Slip.SlipNumber)
            .Select(x => new SalesSlipListItem(
                x.Slip.Id, x.Slip.SlipNumber, x.Order == null ? null : x.Order.OrderNumber, x.Slip.ShipmentDate, x.Slip.SalesDate,
                x.Customer.Name,
                x.Slip.AmountExcludingTax, x.Slip.TaxAmount, x.Slip.Status, x.Slip.ReversalOfId != null))
            .ToPagedResultAsync(search.Page, cancellationToken: ct);
    }

    /// <summary>一覧を開いたときの検索条件。出荷日は1ヵ月前から当日まで。</summary>
    /// <returns> 検索条件。</returns>
    public SalesSlipSearch DefaultSearch()
    {
        var today = timeProvider.Today();
        return new SalesSlipSearch(From: today.AddMonths(-1), To: today);
    }

    /// <summary>受注番号から受注の Id を返す。</summary>
    /// <param name="orderNumber">受注番号。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>受注の Id。</returns>
    public async Task<int> FindOrderIdAsync(string orderNumber, CancellationToken ct = default)
    {
        var number = MasterLookupService.NormalizeCode(orderNumber);
        return await db.SalesOrders.Where(o => o.OrderNumber == number).Select(o => (int?)o.Id).FirstOrDefaultAsync(ct)
            ?? throw new DomainException($"受注番号「{number}」はありません。");
    }

    /// <summary>出荷の画面の内容と初期値。受注残のすべてを出荷する状態にする。</summary>
    /// <param name="orderId">受注の Id。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>出荷できる内容と入力の初期値。</returns>
    public async Task<(ShipSource Source, SalesSlipInput Input)> PrepareAsync(int orderId, CancellationToken ct = default)
    {
        var order = await FindOrderAsync(db.SalesOrders.AsNoTracking(), orderId, ct);
        if (order.Status is SalesOrderStatus.Cancelled or SalesOrderStatus.Shipped or SalesOrderStatus.Lost)
        {
            throw new DomainException("取消、出荷済、失注の受注は出荷できません。");
        }

        var source = await GetSourceAsync(order, ct);
        var today = timeProvider.Today();

        // 受注をそのまま全部出荷する場合は、受注で調整した消費税を引き継ぐ。
        var wholeOrder = order.Lines.All(l => l.ShippedQuantity == 0);
        var shipment = today < order.OrderDate ? order.OrderDate : today;
        var input = new SalesSlipInput
        {
            OrderId = order.Id,
            IssueDate = shipment,
            ShipmentDate = shipment,
            // 納品日の初期値は希望納期（過ぎていれば出荷日）。
            DeliveryDate = order.RequestedDeliveryDate is { } requested && requested > shipment ? requested : shipment,
            OrderRowVersion = Convert.ToBase64String(order.RowVersion),
            Lines = source.Lines.Select(DefaultShipLine).ToList(),
            TaxAdjustments = wholeOrder
                ? order.TaxAdjustments.Select(a => new TaxAdjustmentInput { TaxCategory = a.TaxCategory, TaxAmount = a.TaxAmount }).ToList()
                : [],
        };
        return (source, input);
    }

    /// <summary>受注残のすべてを出荷する初期値。受注の単位で端数なく表せればその単位、表せなければ基準単位。</summary>
    /// <param name="line">出荷できる受注の行。</param>
    /// <returns>出荷する行の初期値。</returns>
    private static ShipLineInput DefaultShipLine(ShipSourceLine line)
    {
        var inOrderUnit = line.RemainingQuantity / line.ConversionQuantity;
        return decimal.Round(inOrderUnit, 2) == inOrderUnit
            ? new ShipLineInput { OrderLineNo = line.OrderLineNo, Quantity = inOrderUnit }
            : new ShipLineInput { OrderLineNo = line.OrderLineNo, Quantity = line.RemainingQuantity, Unit = line.BaseUnit };
    }

    /// <summary>出荷の画面に表示する受注の内容を返す。</summary>
    /// <param name="orderId">受注の Id。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>受注の内容。</returns>
    public async Task<ShipSource> GetSourceAsync(int orderId, CancellationToken ct = default)
        => await GetSourceAsync(await FindOrderAsync(db.SalesOrders.AsNoTracking(), orderId, ct), ct);

    /// <summary>入力中の出荷数量から合計を計算する（画面のプレビュー用）。</summary>
    /// <param name="input">入力内容。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>合計と税額。</returns>
    public async Task<SalesOrderTotals> PreviewAsync(SalesSlipInput input, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        var order = await FindOrderAsync(db.SalesOrders.AsNoTracking(), input.OrderId, ct);
        // 税率は計上する日付で決める。
        var basis = await db.Customers.Where(c => c.Id == order.CustomerId).Select(c => c.RevenueRecognitionBasis).SingleAsync(ct);
        var shipmentDate = input.ShipmentDate ?? timeProvider.Today();
        var date = basis switch
        {
            Domain.Masters.RevenueRecognitionBasis.SalesDate => input.IssueDate ?? shipmentDate,
            Domain.Masters.RevenueRecognitionBasis.Delivery => input.DeliveryDate ?? shipmentDate,
            _ => shipmentDate,
        };

        var units = ShipUnits(order, input.Lines, await UnitOptionsAsync(order, ct), strict: false);
        var lines =
            from entered in input.Lines
            join line in order.Lines on entered.OrderLineNo equals line.LineNo
            where entered.Quantity is > 0 and <= 999999
            select new TaxableLine(
                SalesSlip.ShipmentAmount(line, entered.Quantity!.Value, units.GetValueOrDefault(line.LineNo), order.AmountRounding),
                TaxRateTable.Get(line.TaxCategory, date));

        return new SalesOrderTotals(SalesTax.Calculate(lines, order.Settings, Entered(input)), order.Settings);
    }

    /// <summary>出荷を登録する（基準によっては売上も計上する）。</summary>
    /// <param name="input">入力内容。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>伝票の Id。</returns>
    public async Task<int> CreateAsync(SalesSlipInput input, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        if (await submissions.FindAsync(input.SubmissionToken, SubmissionKind.SalesSlip, ct) is { } existing)
        {
            return existing;
        }

        var order = await FindOrderAsync(db.SalesOrders, input.OrderId, ct);
        var customer = await db.Customers.AsNoTracking().SingleAsync(c => c.Id == order.CustomerId, ct);
        var shipmentDate = input.ShipmentDate ?? throw new DomainException("出荷日を入力してください。");

        if (input.Lines.GroupBy(l => l.OrderLineNo).Any(g => g.Count() > 1))
        {
            throw new DomainException("同じ受注の行が、出荷の行に重複しています。画面を開き直してください。");
        }

        var quantities = input.Lines
            .GroupBy(l => l.OrderLineNo)
            .ToDictionary(g => g.Key, g => g.Sum(l => l.Quantity ?? 0));

        var slip = SalesSlip.Ship(
            await numbers.NextAsync(DocumentType.SalesSlip, ct), order, quantities, shipmentDate,
            customer.RevenueRecognitionBasis, customer.BillingCustomerId ?? customer.Id, Entered(input), input.Note,
            issueDate: input.IssueDate ?? (timeProvider.Today() < order.OrderDate ? order.OrderDate : timeProvider.Today()),
            deliveryDate: input.DeliveryDate,
            billingDate: input.BillingDate,
            units: ShipUnits(order, input.Lines, await UnitOptionsAsync(order, ct), strict: true));

        // 検収基準以外は、登録した時点で基準の日付の売上にする（納品日が先の日付でも）。
        if (slip.RecognitionBasis != Domain.Masters.RevenueRecognitionBasis.Acceptance)
        {
            CheckBillingDate(input.BillingDate, slip.PlannedSalesDate);
            await PostAsync(slip, slip.PlannedSalesDate, ct);
        }

        await RecordPrintSnapshotAsync(slip, ct);
        db.SalesSlips.Add(slip);
        // 受注残が変わるので受注も更新し、同じ受注の同時出荷を行バージョンで防ぐ。
        db.MarkModified(order);
        if (!string.IsNullOrEmpty(input.OrderRowVersion))
        {
            db.SetOriginalRowVersion(order, input.OrderRowVersion);
        }

        submissions.Record(input.SubmissionToken, SubmissionKind.SalesSlip, slip.SlipNumber);
        return await submissions.SaveAsync(() => SaveAsync(ct), input.SubmissionToken, SubmissionKind.SalesSlip, () => slip.Id, ct);
    }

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
        return new SalesOrderTotals(SalesTax.Calculate(lines, settings, Entered(input.TaxAdjustments), deltas), settings);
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

        var staff = await db.Employees.AsNoTracking()
            .FirstOrDefaultAsync(e => e.UserName == currentUser.UserName && e.IsActive, ct);
        var billingId = await BillingIdForAsync(customer, specs.Select(s => s.RelatedSlipNumber), ct);
        await CheckRelatedSlipsAsync(specs.Select(s => s.RelatedSlipNumber), billingId, ct);

        var slip = SalesSlip.Direct(
            await numbers.NextAsync(DocumentType.SalesSlip, ct), customer.Id, billingId, date,
            await SettingsForAsync(customer, ct, ownSettings: billingId == customer.Id), specs, staff?.Id, staff?.DepartmentId, Entered(input.TaxAdjustments), input.Note,
            input.BillingDate);
        CheckBillingDate(input.BillingDate, date);
        await PostAsync(slip, date, ct);

        await RecordPrintSnapshotAsync(slip, ct);
        db.SalesSlips.Add(slip);
        submissions.Record(input.SubmissionToken, SubmissionKind.SalesSlip, slip.SlipNumber);
        return await submissions.SaveAsync(
            () => db.SaveChangesAsync(ct), input.SubmissionToken, SubmissionKind.SalesSlip, () => slip.Id, ct);
    }

    /// <summary>出荷した時点の会社と得意先の内容を伝票に残す（納品書を再発行しても変わらないように）。</summary>
    /// <param name="slip">登録する伝票。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>非同期の処理。</returns>
    private async Task RecordPrintSnapshotAsync(SalesSlip slip, CancellationToken ct)
        => slip.RecordPrintSnapshot((await prints.ForSlipAsync(slip, ct))?.ToJson());

    /// <summary>請求日が計上日より前でないかを確かめる。</summary>
    /// <param name="billingDate">請求日の指定。</param>
    /// <param name="salesDate">計上日。</param>
    private static void CheckBillingDate(DateOnly? billingDate, DateOnly salesDate)
    {
        if (billingDate < salesDate)
        {
            throw new DomainException($"請求日は計上日（{salesDate:yyyy/MM/dd}）以降にしてください。");
        }
    }

    /// <summary>未請求の伝票の請求日を変える。</summary>
    /// <param name="id">伝票の Id。</param>
    /// <param name="date">新しい請求日。</param>
    /// <param name="rowVersion">画面を開いた時点の行バージョン。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>非同期の処理。</returns>
    public async Task ChangeBillingDateAsync(int id, DateOnly date, string rowVersion, CancellationToken ct = default)
    {
        var slip = await FindAsync(db.SalesSlips, id, ct);
        slip.ChangeBillingDate(date);
        SetRowVersion(slip, rowVersion);
        await SaveAsync(ct);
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

    /// <summary>検収基準の出荷を、検収日で売上に計上する。</summary>
    /// <param name="id">伝票の Id。</param>
    /// <param name="acceptanceDate">検収日。</param>
    /// <param name="rowVersion">画面を開いた時点の行バージョン。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>非同期の処理。</returns>
    public async Task AcceptAsync(int id, DateOnly acceptanceDate, string rowVersion, CancellationToken ct = default)
    {
        var slip = await FindAsync(db.SalesSlips, id, ct);
        await PostAsync(slip, acceptanceDate, ct);
        SetRowVersion(slip, rowVersion);
        await SaveAsync(ct);
    }

    /// <summary>計上済みの伝票を赤伝で取り消す。戻り値は赤伝の Id。</summary>
    /// <param name="id">伝票の Id。</param>
    /// <param name="date">赤伝の日付。</param>
    /// <param name="rowVersion">画面を開いた時点の行バージョン。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>赤伝の Id。</returns>
    public async Task<int> ReverseAsync(int id, DateOnly date, string rowVersion, CancellationToken ct = default)
    {
        var slip = await FindAsync(db.SalesSlips, id, ct);
        var order = slip.SalesOrderId is { } orderId ? await FindOrderAsync(db.SalesOrders, orderId, ct) : null;
        var slipNumber = await numbers.NextAsync(DocumentType.SalesSlip, ct);
        var journalNumber = await numbers.NextAsync(DocumentType.Journal, ct);

        var red = slip.Reverse(
            slipNumber, date, order,
            original => original.Reverse(journalNumber, date, $"売上の取消 {slipNumber}（元伝票 {slip.SlipNumber}）"));

        db.SalesSlips.Add(red);
        if (order is not null)
        {
            db.MarkModified(order);
        }

        SetRowVersion(slip, rowVersion);
        await SaveAsync(ct);
        return red.Id;
    }

    /// <summary>訂正の画面の初期値（現在の明細）。</summary>
    /// <param name="id">伝票の Id。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>伝票の詳細と訂正の入力の初期値。</returns>
    public async Task<(SalesSlipDetail Detail, SlipCorrectionInput Input)> PrepareCorrectionAsync(int id, CancellationToken ct = default)
    {
        var detail = await GetDetailAsync(id, ct);
        if (!detail.Slip.CanCorrect)
        {
            throw new DomainException("訂正できるのは、計上済みで請求前の伝票だけです。");
        }

        var input = new SlipCorrectionInput
        {
            RowVersion = detail.RowVersion,
            Lines = detail.Slip.Lines.OrderBy(l => l.LineNo).Select(l => new SlipCorrectionLineInput
            {
                LineNo = l.LineNo,
                Quantity = l.Quantity,
                UnitPrice = l.UnitPrice,
                // 金額の欄は、直接変えた金額と調整の額だけを入れる。値引きなどはプラスで表示する。
                Amount = l.Behavior switch
                {
                    Domain.Masters.LineBehavior.TaxAdjust => l.TaxDelta,
                    Domain.Masters.LineBehavior.AmountAdjust => l.Amount,
                    _ => l.IsAmountOverridden ? Math.Abs(l.Amount) : null,
                },
            }).ToList(),
        };
        return (detail, input);
    }

    /// <summary>請求前の伝票を訂正する（赤伝と訂正後の伝票を作る）。戻り値は訂正後の伝票の Id。</summary>
    /// <param name="id">伝票の Id。</param>
    /// <param name="input">訂正内容。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>訂正後の伝票の Id。</returns>
    public async Task<int> CorrectAsync(int id, SlipCorrectionInput input, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        var slip = await FindAsync(db.SalesSlips, id, ct);
        var order = slip.SalesOrderId is { } orderId ? await FindOrderAsync(db.SalesOrders, orderId, ct) : null;
        var redNumber = await numbers.NextAsync(DocumentType.SalesSlip, ct);
        var correctedNumber = await numbers.NextAsync(DocumentType.SalesSlip, ct);
        var reverseNumber = await numbers.NextAsync(DocumentType.Journal, ct);
        var journalNumber = await numbers.NextAsync(DocumentType.Journal, ct);
        var accounts = await SalesAccountsAsync(ct);
        var date = slip.SalesDate ?? throw new DomainException("訂正できるのは、計上済みで請求前の伝票だけです。");

        var (red, corrected) = slip.Correct(
            redNumber, correctedNumber,
            input.Lines.Select(l => new SlipLineCorrection(l.LineNo, l.Quantity ?? 0, l.UnitPrice ?? 0, l.Amount)).ToList(),
            order,
            original => original.Reverse(reverseNumber, date, $"売上の訂正 {redNumber}（元伝票 {slip.SlipNumber}）"),
            posted => SalesJournal(posted, journalNumber, date, accounts));

        db.SalesSlips.Add(red);
        db.SalesSlips.Add(corrected);
        if (order is not null)
        {
            db.MarkModified(order);
        }

        SetRowVersion(slip, input.RowVersion);
        await SaveAsync(ct);
        return corrected.Id;
    }

    /// <summary>未検収の出荷を取り消して、受注残に戻す。</summary>
    /// <param name="id">伝票の Id。</param>
    /// <param name="rowVersion">画面を開いた時点の行バージョン。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>非同期の処理。</returns>
    public async Task CancelShipmentAsync(int id, string rowVersion, CancellationToken ct = default)
    {
        var slip = await FindAsync(db.SalesSlips, id, ct);
        var order = slip.SalesOrderId is { } orderId ? await FindOrderAsync(db.SalesOrders, orderId, ct) : null;
        slip.CancelShipment(order);
        if (order is not null)
        {
            db.MarkModified(order);
        }

        SetRowVersion(slip, rowVersion);
        await SaveAsync(ct);
    }

    /// <summary>伝票の詳細を返す。</summary>
    /// <param name="id">伝票の Id。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>詳細。</returns>
    public async Task<SalesSlipDetail> GetDetailAsync(int id, CancellationToken ct = default)
    {
        var slip = await FindAsync(db.SalesSlips.AsNoTracking(), id, ct);
        var orderNumber = await db.SalesOrders.Where(o => o.Id == slip.SalesOrderId).Select(o => o.OrderNumber).FirstOrDefaultAsync(ct);
        var customer = await db.Customers.AsNoTracking().SingleAsync(c => c.Id == slip.CustomerId, ct);
        var billingName = await db.Customers.Where(c => c.Id == slip.BillingCustomerId).Select(c => c.Name).SingleAsync(ct);
        var staffName = await db.Employees.Where(e => e.Id == slip.StaffEmployeeId).Select(e => e.Name).FirstOrDefaultAsync(ct);
        var departmentName = await db.Departments.Where(d => d.Id == slip.DepartmentId).Select(d => d.Name).FirstOrDefaultAsync(ct);
        var productIds = slip.Lines.Select(l => l.ProductId).OfType<int>().ToList();
        var codes = await db.Products.Where(p => productIds.Contains(p.Id)).ToDictionaryAsync(p => p.Id, p => p.Code, ct);

        var reversalOf = await ReferenceAsync(s => s.Id == slip.ReversalOfId, ct);
        var reversedBy = await ReferenceAsync(s => s.ReversalOfId == slip.Id, ct);
        var journal = slip.JournalEntry is null ? null : (await journals.ToViewsAsync([slip.JournalEntry], ct))[0];
        var correctionOf = await ReferenceAsync(s => s.Id == slip.CorrectionOfId, ct);
        var correctedBy = await ReferenceAsync(s => s.CorrectionOfId == slip.Id, ct);

        return new SalesSlipDetail(
            slip, slip.SalesOrderId, orderNumber, customer.Code, customer.Name, billingName, staffName, departmentName,
            codes, reversalOf, reversedBy, journal, Convert.ToBase64String(slip.RowVersion))
        {
            CorrectionOf = correctionOf,
            CorrectedBy = correctedBy,
        };
    }

    /// <summary>受注の画面に出す、その受注の出荷・売上伝票。</summary>
    /// <param name="orderId">受注の Id。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>伝票の一覧。</returns>
    public async Task<IReadOnlyList<SalesSlipListItem>> ListByOrderAsync(int orderId, CancellationToken ct = default)
        => await (
            from s in db.SalesSlips.AsNoTracking()
            join o in db.SalesOrders on s.SalesOrderId equals o.Id
            join c in db.Customers on s.CustomerId equals c.Id
            where s.SalesOrderId == orderId
            orderby s.SlipNumber
            select new SalesSlipListItem(
                s.Id, s.SlipNumber, o.OrderNumber, s.ShipmentDate, s.SalesDate, c.Name,
                s.AmountExcludingTax, s.TaxAmount, s.Status, s.ReversalOfId != null))
            .ToListAsync(ct);

    /// <summary>条件に一致する伝票への参照を返す。</summary>
    /// <param name="predicate">条件。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>参照（なければ null）。</returns>
    private Task<SlipReference?> ReferenceAsync(System.Linq.Expressions.Expression<Func<SalesSlip, bool>> predicate, CancellationToken ct)
        => db.SalesSlips.AsNoTracking().Where(predicate)
            .Select(s => new SlipReference(s.Id, s.SlipNumber))
            .FirstOrDefaultAsync(ct);

    /// <summary>受注から出荷の画面に表示する内容を作る。</summary>
    /// <param name="order">受注。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>受注の内容。</returns>
    private async Task<ShipSource> GetSourceAsync(SalesOrder order, CancellationToken ct)
    {
        var customer = await db.Customers.AsNoTracking().SingleAsync(c => c.Id == order.CustomerId, ct);
        var productIds = order.Lines.Select(l => l.ProductId).OfType<int>().ToList();
        var codes = await db.Products.Where(p => productIds.Contains(p.Id)).ToDictionaryAsync(p => p.Id, p => p.Code, ct);
        var options = await UnitOptionsAsync(order, ct);

        return new ShipSource(
            order.Id, order.OrderNumber, order.OrderDate, customer.Code, customer.Name, order.DeliveryName,
            customer.RevenueRecognitionBasis,
            order.Lines.OrderBy(l => l.LineNo)
                .Select(l => new ShipSourceLine(
                    l.LineNo, codes.GetValueOrDefault(l.ProductId ?? 0, string.Empty), l.ProductName, l.Unit, l.UnitPrice, l.Quantity, l.ShippedQuantity,
                    l.RemainingQuantity, l.BaseUnit, l.ConversionQuantity, options[l.LineNo]))
                .ToList(),
            customer.Id,
            order.RequestedDeliveryDate);
    }

    /// <summary>
    /// 行ごとに、出荷で選べる単位（受注の単位、基準単位、商品に登録した単位）。
    /// 単価は、受注の単価を基準単位あたりに直して換算数量を掛けた値（小数3桁）。
    /// </summary>
    /// <param name="order">受注。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>受注の行番号ごとの選べる単位。</returns>
    private async Task<Dictionary<int, IReadOnlyList<UnitOption>>> UnitOptionsAsync(SalesOrder order, CancellationToken ct)
    {
        var productIds = order.Lines.Select(l => l.ProductId).OfType<int>().ToList();
        var extra = await db.ProductUnits.AsNoTracking().Where(u => productIds.Contains(u.ProductId)).OrderBy(u => u.DisplayOrder).ToListAsync(ct);
        var names = await db.Units.AsNoTracking().ToDictionaryAsync(u => u.Id, u => u.Name, ct);

        return order.Lines.ToDictionary(l => l.LineNo, l =>
        {
            var perBase = l.UnitPrice / l.ConversionQuantity;
            UnitOption Of(string name, decimal conversion)
                => new(name, conversion, Math.Round(perBase * conversion, 3, MidpointRounding.AwayFromZero));

            var list = new List<UnitOption> { new(l.Unit, l.ConversionQuantity, l.UnitPrice), Of(l.BaseUnit, 1) };
            list.AddRange(extra.Where(u => u.ProductId == l.ProductId).Select(u => Of(names[u.UnitId], u.ConversionQuantity)));
            return (IReadOnlyList<UnitOption>)list.DistinctBy(o => o.Name).ToList();
        });
    }

    /// <summary>入力した単位を、受注と違う単位で出荷する行の指定にする。受注と同じ単位は含めない。</summary>
    /// <param name="order">受注。</param>
    /// <param name="lines">入力した出荷の行。</param>
    /// <param name="options">受注の行番号ごとの選べる単位。</param>
    /// <param name="strict">true なら選べない単位をエラーにする（プレビューでは無視する）。</param>
    /// <returns>受注の行番号ごとの出荷の単位。</returns>
    private static Dictionary<int, ShipmentUnit> ShipUnits(
        SalesOrder order, IReadOnlyList<ShipLineInput> lines, Dictionary<int, IReadOnlyList<UnitOption>> options, bool strict)
    {
        var result = new Dictionary<int, ShipmentUnit>();
        foreach (var entered in lines.Where(l => !string.IsNullOrWhiteSpace(l.Unit)))
        {
            var name = entered.Unit!.Trim();
            var line = order.Lines.SingleOrDefault(l => l.LineNo == entered.OrderLineNo);
            if (line is null || name == line.Unit)
            {
                continue;
            }

            var option = options[line.LineNo].FirstOrDefault(o => o.Name == name);
            if (option is null)
            {
                if (strict)
                {
                    throw new DomainException($"受注{line.LineNo}行目：単位「{name}」では出荷できません。");
                }

                continue;
            }

            result[line.LineNo] = new ShipmentUnit(option.Name, option.ConversionQuantity, option.UnitPrice);
        }

        return result;
    }

    /// <summary>
    /// 売上を計上して仕訳を作る：借方 売掛金（税込）／貸方 売上（税抜）、仮受消費税。
    /// </summary>
    /// <param name="slip">伝票。</param>
    /// <param name="salesDate">計上日。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>非同期の処理。</returns>
    private async Task PostAsync(SalesSlip slip, DateOnly salesDate, CancellationToken ct)
    {
        await OpeningBalances.EnsureAfterCutoverAsync(db, [slip.CustomerId, slip.BillingCustomerId], salesDate, ct);
        var accounts = await SalesAccountsAsync(ct);
        var journalNumber = await numbers.NextAsync(DocumentType.Journal, ct);

        slip.Post(salesDate, posted => SalesJournal(posted, journalNumber, salesDate, accounts));
    }

    /// <summary>売上の仕訳で使う勘定科目の Id を読み込む。</summary>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>勘定科目コードと Id。</returns>
    private async Task<Dictionary<string, int>> SalesAccountsAsync(CancellationToken ct)
    {
        string[] codes = [SystemAccountCodes.AccountsReceivable, SystemAccountCodes.Sales, SystemAccountCodes.ProvisionalTaxReceived];
        return await db.Accounts.AsNoTracking()
            .Where(a => codes.Contains(a.Code))
            .ToDictionaryAsync(a => a.Code, a => a.Id, ct);
    }

    /// <summary>売上の仕訳を作る。</summary>
    /// <param name="posted">計上した伝票。</param>
    /// <param name="number">仕訳番号。</param>
    /// <param name="date">計上日。</param>
    /// <param name="accounts">勘定科目コードと Id。</param>
    /// <returns>仕訳。</returns>
    private static JournalEntry SalesJournal(
        SalesSlip posted, string number, DateOnly date, Dictionary<string, int> accounts)
        => JournalEntry.Create(
            number, date, $"売上 {posted.SlipNumber}",
            [
                JournalLine.OfDebit(accounts[SystemAccountCodes.AccountsReceivable], posted.AmountIncludingTax, posted.BillingCustomerId),
                JournalLine.OfCredit(accounts[SystemAccountCodes.Sales], posted.AmountExcludingTax),
                JournalLine.OfCredit(accounts[SystemAccountCodes.ProvisionalTaxReceived], posted.TaxAmount),
            ]);

    /// <summary>出荷の入力から手入力の消費税をまとめる。</summary>
    /// <param name="input">入力内容。</param>
    /// <returns>税区分ごとの消費税額。</returns>
    private static Dictionary<TaxCategory, decimal> Entered(SalesSlipInput input) => Entered(input.TaxAdjustments);

    /// <summary>手入力の消費税を税区分ごとにまとめる。</summary>
    /// <param name="adjustments">入力された消費税額。</param>
    /// <returns>税区分ごとの消費税額。</returns>
    private static Dictionary<TaxCategory, decimal> Entered(IEnumerable<TaxAdjustmentInput> adjustments)
        => adjustments
            .Where(a => a.TaxAmount.HasValue)
            .GroupBy(a => a.TaxCategory)
            .ToDictionary(g => g.Key, g => g.Last().TaxAmount!.Value);

    /// <summary>明細を含めて受注を読み込む。</summary>
    /// <param name="query">受注の問い合わせ。</param>
    /// <param name="id">受注の Id。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>受注。</returns>
    private static async Task<SalesOrder> FindOrderAsync(IQueryable<SalesOrder> query, int id, CancellationToken ct)
        => await query.Include(o => o.Lines).Include(o => o.TaxAdjustments).SingleOrDefaultAsync(o => o.Id == id, ct)
            ?? throw NotFoundException.For<SalesOrder>(id);

    /// <summary>明細と税と仕訳を含めて伝票を読み込む。</summary>
    /// <param name="query">伝票の問い合わせ。</param>
    /// <param name="id">伝票の Id。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>伝票。</returns>
    private static async Task<SalesSlip> FindAsync(IQueryable<SalesSlip> query, int id, CancellationToken ct)
        => await query.Include(s => s.Lines).Include(s => s.Taxes).Include(s => s.JournalEntry!).ThenInclude(j => j.Lines)
            .SingleOrDefaultAsync(s => s.Id == id, ct)
            ?? throw NotFoundException.For<SalesSlip>(id);

    /// <summary>画面を開いた時点の行バージョンを設定する。</summary>
    /// <param name="slip">伝票。</param>
    /// <param name="rowVersion">行バージョン。</param>
    private void SetRowVersion(SalesSlip slip, string? rowVersion)
    {
        db.SetOriginalRowVersion(slip, rowVersion);
    }

    /// <summary>変更を保存し、同時更新は分かるエラーにする。</summary>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>非同期の処理。</returns>
    private async Task SaveAsync(CancellationToken ct)
    {
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException ex)
        {
            throw new ConcurrencyException("他のユーザーが先に更新しました。画面を開き直してから、もう一度操作してください。", ex);
        }
    }
}
