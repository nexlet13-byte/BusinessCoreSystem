using System.ComponentModel.DataAnnotations;
using BusinessCore.Application.Abstractions;
using BusinessCore.Application.Common;
using BusinessCore.Domain.Accounting;
using BusinessCore.Domain.Billing;
using BusinessCore.Domain.Common;
using Microsoft.EntityFrameworkCore;

namespace BusinessCore.Application.Billing;

/// <summary>貸倒引当金の設定の入力内容。</summary>
public sealed class AllowanceProvisionInput
{
    /// <summary>対象の月末。</summary>
    [Display(Name = "対象月末")]
    [Required(ErrorMessage = "{0}を入力してください。")]
    [DataType(DataType.Date)]
    public DateOnly? AsOfDate { get; set; }

    /// <summary>当月に発生した売掛金の率（%）。</summary>
    [Display(Name = "当月の率")]
    [Required(ErrorMessage = "{0}を入力してください。")]
    [Range(typeof(decimal), "0", "100", ErrorMessage = "{0}は 0 から 100 の間で入力してください。")]
    public decimal? RateCurrent { get; set; }

    /// <summary>1か月前に発生した売掛金の率（%）。</summary>
    [Display(Name = "1か月前の率")]
    [Required(ErrorMessage = "{0}を入力してください。")]
    [Range(typeof(decimal), "0", "100", ErrorMessage = "{0}は 0 から 100 の間で入力してください。")]
    public decimal? RateOneMonth { get; set; }

    /// <summary>2か月前に発生した売掛金の率（%）。</summary>
    [Display(Name = "2か月前の率")]
    [Required(ErrorMessage = "{0}を入力してください。")]
    [Range(typeof(decimal), "0", "100", ErrorMessage = "{0}は 0 から 100 の間で入力してください。")]
    public decimal? RateTwoMonths { get; set; }

    /// <summary>3か月以上前に発生した売掛金の率（%）。</summary>
    [Display(Name = "3か月以上前の率")]
    [Required(ErrorMessage = "{0}を入力してください。")]
    [Range(typeof(decimal), "0", "100", ErrorMessage = "{0}は 0 から 100 の間で入力してください。")]
    public decimal? RateThreeMonthsOrMore { get; set; }

    /// <summary>区分ごとの率にする。</summary>
    /// <returns>率。</returns>
    public AllowanceRates ToRates()
        => new(
            RateCurrent ?? throw new DomainException("当月の率を入力してください。"),
            RateOneMonth ?? throw new DomainException("1か月前の率を入力してください。"),
            RateTwoMonths ?? throw new DomainException("2か月前の率を入力してください。"),
            RateThreeMonthsOrMore ?? throw new DomainException("3か月以上前の率を入力してください。"));
}

/// <summary>設定の計算結果（設定する前に画面で見せる内容）。</summary>
/// <param name="AsOfDate">対象の月末。</param>
/// <param name="Rates">区分ごとの率。</param>
/// <param name="Targets">区分ごとの対象の売掛金。</param>
/// <param name="Amounts">区分ごとの必要額。</param>
/// <param name="BalanceBefore">設定前の貸倒引当金の残高。</param>
public sealed record AllowancePreview(
    DateOnly AsOfDate, AllowanceRates Rates, AgingBuckets Targets, AgingBuckets Amounts, decimal BalanceBefore)
{
    /// <summary>必要額の合計。</summary>
    public decimal Required => Amounts.Total;

    /// <summary>差額。プラスは繰入、マイナスは戻入。</summary>
    public decimal Adjustment => Required - BalanceBefore;
}

/// <summary>貸倒引当金の設定の一覧の1行。</summary>
/// <param name="Id">設定の Id。</param>
/// <param name="AsOfDate">対象の月末。</param>
/// <param name="Rates">区分ごとの率。</param>
/// <param name="Targets">対象の売掛金（合計は Total）。</param>
/// <param name="Required">必要額。</param>
/// <param name="BalanceBefore">設定前の残高。</param>
/// <param name="Adjustment">差額（プラスは繰入、マイナスは戻入）。</param>
/// <param name="Status">状態。</param>
/// <param name="JournalNumber">仕訳番号。</param>
/// <param name="IsLatest">有効な設定のうち最後のもの（取り消せる設定）か。</param>
/// <param name="RowVersion">行バージョン。</param>
public sealed record AllowanceProvisionListItem(
    int Id, DateOnly AsOfDate, AllowanceRates Rates, AgingBuckets Targets, decimal Required, decimal BalanceBefore,
    decimal Adjustment, AllowanceProvisionStatus Status, string? JournalNumber, bool IsLatest, string RowVersion);

/// <summary>
/// 貸倒引当金の設定（差額補充法）。月末の売掛金を年齢表の区分で分け、区分ごとの率を掛けた必要額と
/// 貸倒引当金の残高との差額を、繰入か戻入の仕訳にする。
/// </summary>
/// <param name="db">データベース。</param>
/// <param name="aging">売掛金年齢表の集計。</param>
/// <param name="numbers">伝票番号の採番。</param>
public sealed class AllowanceProvisionService(IAppDbContext db, ReceivableAgingService aging, IDocumentNumberGenerator numbers)
{
    /// <summary>設定の一覧を、対象月末の新しい順で返す。</summary>
    /// <param name="page">ページ番号。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>一覧の1ページ分。</returns>
    public async Task<PagedResult<AllowanceProvisionListItem>> SearchAsync(int page, CancellationToken ct = default)
    {
        var latest = await LatestActiveDateAsync(ct);
        var result = await db.AllowanceProvisions.AsNoTracking()
            .Include(p => p.JournalEntry)
            .OrderByDescending(p => p.AsOfDate).ThenByDescending(p => p.Id)
            .ToPagedResultAsync(page, cancellationToken: ct);
        var items = result.Items
            .Select(p => new AllowanceProvisionListItem(
                p.Id, p.AsOfDate, p.Rates, p.Targets, p.RequiredAmount, p.BalanceBefore, p.Adjustment, p.Status,
                p.JournalEntry?.EntryNumber, p.Status == AllowanceProvisionStatus.Active && p.AsOfDate == latest,
                Convert.ToBase64String(p.RowVersion)))
            .ToList();
        return new PagedResult<AllowanceProvisionListItem>(items, result.Page, result.PageSize, result.TotalCount);
    }

    /// <summary>設定画面の率の初期値。前回の設定の率で、なければ0。</summary>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>率。</returns>
    public async Task<AllowanceRates> DefaultRatesAsync(CancellationToken ct = default)
    {
        var last = await db.AllowanceProvisions.AsNoTracking()
            .Where(p => p.Status == AllowanceProvisionStatus.Active)
            .OrderByDescending(p => p.AsOfDate).FirstOrDefaultAsync(ct);
        return last?.Rates ?? new AllowanceRates(0, 0, 0, 0);
    }

    /// <summary>設定した場合の内容を計算する（保存はしない）。</summary>
    /// <param name="input">入力内容。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>計算結果。</returns>
    public async Task<AllowancePreview> PreviewAsync(AllowanceProvisionInput input, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        var asOf = input.AsOfDate ?? throw new DomainException("対象月末を入力してください。");
        AllowanceProvision.EnsureAsOfDate(asOf);
        var rates = input.ToRates();
        rates.Validate();
        await EnsureAfterLatestAsync(asOf, ct);

        var perCustomer = await aging.AgeAsync(new DateOnly(asOf.Year, asOf.Month, 1), asOf, ct);
        var targets = AllowanceCalculator.Targets(perCustomer.Values);
        return new AllowancePreview(
            asOf, rates, targets, AllowanceCalculator.Required(targets, rates), await BalanceAsync(asOf, ct));
    }

    /// <summary>貸倒引当金を設定して、繰入か戻入の仕訳を作る。</summary>
    /// <param name="input">入力内容。</param>
    /// <param name="expectedAdjustment">画面に表示した差額。計算した後に残高や率が変わっていたら、設定しない。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>設定の Id。</returns>
    public async Task<int> CreateAsync(AllowanceProvisionInput input, decimal? expectedAdjustment = null, CancellationToken ct = default)
    {
        // 最後の有効な設定を、計算の前に追跡付きで読んで保存の条件に入れる。
        // 同時にその設定が取り消されたり、別の月末が設定されたりしたら、残高の前提が変わるので保存させない。
        var latest = await db.AllowanceProvisions
            .Where(p => p.Status == AllowanceProvisionStatus.Active)
            .OrderByDescending(p => p.AsOfDate).FirstOrDefaultAsync(ct);
        if (latest is not null)
        {
            db.MarkModified(latest);
        }

        var preview = await PreviewAsync(input, ct);
        if (expectedAdjustment is { } expected && expected != preview.Adjustment)
        {
            throw new DomainException("計算した後に、売掛金や貸倒引当金の残高、率が変わりました。もう一度「計算する」を押して、内容を確かめてください。");
        }

        if (preview.Adjustment == 0)
        {
            // 仕訳番号を使う前に確かめる（欠番を作らない）。
            throw new DomainException("貸倒引当金の残高が必要額と同じなので、設定は不要です。");
        }

        if (preview.Adjustment < 0 && await AllowanceBalance.MinimumFromAsync(db, preview.AsOfDate, ct) + preview.Adjustment < 0)
        {
            // 戻入で引当金を減らすと、この月末より後に登録された貸倒れの取崩しが、残高を超えてしまう。
            throw new DomainException("この月末より後の日付に、貸倒引当金を取り崩した貸倒れの入金があります。戻入すると引当金が足りなくなるので、先にその入金を取り消してください。");
        }

        var accounts = await db.Accounts.AsNoTracking()
            .Where(a => a.Code == SystemAccountCodes.AllowanceForDoubtfulAccounts
                || a.Code == SystemAccountCodes.ProvisionForDoubtfulAccounts
                || a.Code == SystemAccountCodes.AllowanceReversal)
            .ToDictionaryAsync(a => a.Code, a => a.Id, ct);
        if (accounts.Count != 3)
        {
            throw new DomainException("貸倒引当金の設定に使う勘定科目（貸倒引当金・貸倒引当金繰入・貸倒引当金戻入）がありません。");
        }

        var number = await numbers.NextAsync(DocumentType.Journal, ct);
        var provision = AllowanceProvision.Register(
            preview.AsOfDate, preview.Rates, preview.Targets, preview.BalanceBefore,
            adjustment => adjustment > 0
                ? JournalEntry.Create(number, preview.AsOfDate, $"貸倒引当金の繰入（{preview.AsOfDate:yyyy/MM}末）",
                [
                    JournalLine.OfDebit(accounts[SystemAccountCodes.ProvisionForDoubtfulAccounts], adjustment),
                    JournalLine.OfCredit(accounts[SystemAccountCodes.AllowanceForDoubtfulAccounts], adjustment),
                ])
                : JournalEntry.Create(number, preview.AsOfDate, $"貸倒引当金の戻入（{preview.AsOfDate:yyyy/MM}末）",
                [
                    JournalLine.OfDebit(accounts[SystemAccountCodes.AllowanceForDoubtfulAccounts], -adjustment),
                    JournalLine.OfCredit(accounts[SystemAccountCodes.AllowanceReversal], -adjustment),
                ]));

        db.AllowanceProvisions.Add(provision);
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (ex.InnerException?.Message.Contains("IX_AllowanceProvisions_AsOfDate", StringComparison.Ordinal) == true)
        {
            throw new DomainException("この月末の貸倒引当金は、他のユーザーが先に設定しました。一覧を確認してください。");
        }
        catch (DbUpdateConcurrencyException ex)
        {
            throw new ConcurrencyException("他のユーザーが先に設定か取消をしました。一覧を開き直してから、もう一度操作してください。", ex);
        }

        return provision.Id;
    }

    /// <summary>設定を取り消す。有効な設定のうち、最後のものだけ取り消せる。</summary>
    /// <param name="id">設定の Id。</param>
    /// <param name="rowVersion">画面を開いた時点の行バージョン。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>非同期の処理。</returns>
    public async Task CancelAsync(int id, string rowVersion, CancellationToken ct = default)
    {
        var provision = await db.AllowanceProvisions
            .Include(p => p.JournalEntry!).ThenInclude(j => j.Lines)
            .SingleOrDefaultAsync(p => p.Id == id, ct)
            ?? throw NotFoundException.For<AllowanceProvision>(id);
        if (await db.AllowanceProvisions.AnyAsync(
                p => p.Status == AllowanceProvisionStatus.Active && p.AsOfDate > provision.AsOfDate, ct))
        {
            throw new DomainException("これより後の月末の設定があります。後の設定から順に取り消してください。");
        }

        if (provision.Status != AllowanceProvisionStatus.Active)
        {
            // 仕訳番号を使う前に確かめる（欠番を作らない）。
            throw new DomainException("この設定は取り消し済みです。");
        }

        if (provision.Adjustment > 0
            && await AllowanceBalance.MinimumFromAsync(db, provision.AsOfDate, ct) - provision.Adjustment < 0)
        {
            // 繰入を取り消して引当金を減らすと、この月末以降に登録された貸倒れの取崩しが、残高を超えてしまう。
            throw new DomainException("この設定で増えた貸倒引当金を、貸倒れの入金で取り崩しています。先にその入金を取り消してください。");
        }

        var number = await numbers.NextAsync(DocumentType.Journal, ct);
        provision.Cancel(j => j.Reverse(number, provision.AsOfDate, $"貸倒引当金の設定の取消（元 {j.EntryNumber}）"));
        db.SetOriginalRowVersion(provision, rowVersion);

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException ex)
        {
            throw new ConcurrencyException("他のユーザーが先に更新しました。画面を開き直してから、もう一度操作してください。", ex);
        }
    }

    /// <summary>有効な設定のうち、最後の月末を返す。</summary>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>月末（設定がなければ null）。</returns>
    private async Task<DateOnly?> LatestActiveDateAsync(CancellationToken ct)
        => await db.AllowanceProvisions.AsNoTracking()
            .Where(p => p.Status == AllowanceProvisionStatus.Active)
            .Select(p => (DateOnly?)p.AsOfDate).MaxAsync(ct);

    /// <summary>設定する月末が、有効な設定の最後の月末より後であることを確認する。</summary>
    /// <param name="asOf">対象の月末。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>非同期の処理。</returns>
    private async Task EnsureAfterLatestAsync(DateOnly asOf, CancellationToken ct)
    {
        if (await LatestActiveDateAsync(ct) is { } latest && asOf <= latest)
        {
            throw new DomainException($"{latest:yyyy/MM/dd} の設定があります。それより後の月末を指定するか、後の設定から順に取り消してください。");
        }
    }

    /// <summary>月末までの仕訳から、貸倒引当金の残高（貸方 − 借方）を求める。</summary>
    /// <param name="asOf">月末。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>貸倒引当金の残高。</returns>
    private async Task<decimal> BalanceAsync(DateOnly asOf, CancellationToken ct)
        => await AllowanceBalance.AsOfAsync(db, asOf, ct);
}
