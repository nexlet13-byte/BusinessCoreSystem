using System.Globalization;
using System.Text.Json.Serialization;
using BusinessCore.Application.Abstractions;
using BusinessCore.Application.Common;
using BusinessCore.Domain.Accounting;
using BusinessCore.Domain.Common;
using Microsoft.EntityFrameworkCore;

namespace BusinessCore.Application.Accounting;

/// <summary>給与の支給の送信の入力。金額はすべて円単位の 0 以上の整数。</summary>
public sealed class PayrollJournalInput
{
    /// <summary>送信番号。同じ番号の2回目は、新しく登録しない。</summary>
    public Guid? SubmissionToken { get; set; }

    /// <summary>対象月（<c>yyyy-MM</c>）。</summary>
    public string? PayrollMonth { get; set; }

    /// <summary>支給日（仕訳の日付）。</summary>
    public DateOnly? PaymentDate { get; set; }

    /// <summary>総支給額。</summary>
    public decimal? Gross { get; set; }

    /// <summary>源泉所得税。</summary>
    public decimal? WithholdingTax { get; set; }

    /// <summary>住民税。</summary>
    public decimal? ResidentTax { get; set; }

    /// <summary>社会保険料の本人負担分。</summary>
    public decimal? SocialInsuranceEmployee { get; set; }

    /// <summary>雇用保険料の本人負担分。</summary>
    public decimal? EmploymentInsuranceEmployee { get; set; }

    /// <summary>差引支給額（振込額）。</summary>
    public decimal? NetPay { get; set; }

    /// <summary>社会保険料の会社負担分。</summary>
    public decimal? SocialInsuranceEmployer { get; set; }

    /// <summary>労働保険料（雇用保険・労災保険）の会社負担分。</summary>
    public decimal? LaborInsuranceEmployer { get; set; }
}

/// <summary>納付の1行の入力。</summary>
public sealed class PayrollPaymentItemInput
{
    /// <summary>納付の種類（<c>WithholdingTax</c>、<c>ResidentTax</c>、<c>SocialInsurance</c>、<c>EmploymentInsurance</c>、<c>LaborInsurance</c>）。</summary>
    [JsonConverter(typeof(JsonStringEnumConverter))]
    public PayrollPaymentKind? Kind { get; set; }

    /// <summary>金額（1円以上の整数）。</summary>
    public decimal? Amount { get; set; }
}

/// <summary>預り金などの納付の送信の入力。</summary>
public sealed class PayrollPaymentInput
{
    /// <summary>送信番号。同じ番号の2回目は、新しく登録しない。</summary>
    public Guid? SubmissionToken { get; set; }

    /// <summary>納付日（仕訳の日付）。</summary>
    public DateOnly? PaymentDate { get; set; }

    /// <summary>納付の明細（種類ごとに1行）。</summary>
    public List<PayrollPaymentItemInput?> Items { get; set; } = [];
}

/// <summary>登録の結果。</summary>
/// <param name="SubmissionToken">送信番号。</param>
/// <param name="EntryNumbers">作った仕訳の番号（給与は支給の仕訳、会社負担の仕訳の順）。</param>
/// <param name="AlreadyRegistered">同じ送信番号で、すでに登録されていたか（そのときは、新しい仕訳は作っていない）。</param>
public sealed record PayrollPostingResult(Guid SubmissionToken, IReadOnlyList<string> EntryNumbers, bool AlreadyRegistered);

/// <summary>取消の結果。</summary>
/// <param name="SubmissionToken">送信番号。</param>
/// <param name="CancelEntryNumbers">取消の赤仕訳の番号。</param>
/// <param name="AlreadyCancelled">すでに取り消し済みだったか（そのときは、新しい仕訳は作っていない）。</param>
public sealed record PayrollCancelResult(Guid SubmissionToken, IReadOnlyList<string> CancelEntryNumbers, bool AlreadyCancelled);

/// <summary>登録の状態（勤怠システムが突き合わせに使う）。</summary>
/// <param name="SubmissionToken">送信番号。</param>
/// <param name="Kind">種類（<c>Payroll</c> か <c>Payment</c>）。</param>
/// <param name="PayrollMonth">対象月（<c>yyyy-MM</c>。納付は null）。</param>
/// <param name="PostingDate">仕訳の日付。</param>
/// <param name="IsCancelled">取り消し済みか。</param>
/// <param name="EntryNumbers">仕訳の番号。</param>
/// <param name="CancelEntryNumbers">取消の赤仕訳の番号（取り消していなければ空）。</param>
public sealed record PayrollPostingStatusView(
    Guid SubmissionToken, string Kind, string? PayrollMonth, DateOnly PostingDate, bool IsCancelled,
    IReadOnlyList<string> EntryNumbers, IReadOnlyList<string> CancelEntryNumbers);

/// <summary>
/// 給与・預り金の仕訳の登録・取消・照会。勤怠システムから API で呼ばれる。
/// 送信番号で二重登録を防ぎ、同じ月の給与は、取り消されていない登録を1つだけ持てる。
/// </summary>
/// <param name="db">データベース。</param>
/// <param name="numbers">伝票番号の採番。</param>
public sealed class PayrollJournalService(IAppDbContext db, IDocumentNumberGenerator numbers)
{
    /// <summary>送信番号の一意索引の名前（データベースの索引名と同じ）。</summary>
    private const string TokenIndex = "IX_PayrollPostings_Token";

    /// <summary>対象月の一意索引の名前。</summary>
    private const string MonthIndex = "IX_PayrollPostings_ActiveMonth";

    /// <summary>給与の支給（と会社負担）の仕訳を登録する。同じ送信番号で同じ内容なら、新しく登録せず、登録済みの結果を返す。</summary>
    /// <param name="input">入力。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>登録の結果。</returns>
    /// <exception cref="DomainException">入力の誤り（400）。</exception>
    /// <exception cref="ConcurrencyException">同じ送信番号で内容が違う、取り消し済みの送信番号、同じ月の給与が登録済み（409）。</exception>
    public async Task<PayrollPostingResult> RegisterPayrollAsync(PayrollJournalInput input, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        var token = RequireToken(input.SubmissionToken);
        var month = ParseMonth(input.PayrollMonth);
        var date = input.PaymentDate ?? throw new DomainException("支給日（paymentDate）を指定してください。");
        var amounts = ToAmounts(input);
        if (date < month)
        {
            throw new DomainException("支給日（paymentDate）は、対象月の初日以降にしてください。");
        }

        var signature = PayrollJournalBuilder.Signature(month, date, amounts);
        if (await FindExistingAsync(token, PayrollPostingKind.Payroll, signature, ct) is { } existing)
        {
            return existing;
        }

        PayrollJournalBuilder.Validate(amounts);
        if (await db.PayrollPostings.AnyAsync(p => p.Kind == PayrollPostingKind.Payroll && p.Status == PayrollPostingStatus.Active && p.PayrollMonth == month, ct))
        {
            throw new ConcurrencyException($"{month.Year}年{month.Month}月の給与は、すでに登録されています。やり直すときは、先に取り消してください。");
        }

        var accounts = await AccountsAsync(ct);
        var hasEmployer = PayrollJournalBuilder.HasEmployerCost(amounts);
        // 仕訳番号は、検査がすべて済んでから使う（欠番を作らない）。
        var payroll = PayrollJournalBuilder.Payroll(amounts, month, date, await numbers.NextAsync(DocumentType.Journal, ct), accounts);
        var employer = hasEmployer
            ? PayrollJournalBuilder.Employer(amounts, month, date, await numbers.NextAsync(DocumentType.Journal, ct), accounts)
            : null;

        return await SaveAsync(PayrollPosting.ForPayroll(token, signature, month, date, payroll, employer), signature, ct);
    }

    /// <summary>預り金などの納付の仕訳を登録する。同じ送信番号で同じ内容なら、新しく登録せず、登録済みの結果を返す。</summary>
    /// <param name="input">入力。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>登録の結果。</returns>
    /// <exception cref="DomainException">入力の誤り（400）。</exception>
    /// <exception cref="ConcurrencyException">同じ送信番号で内容が違う、取り消し済みの送信番号（409）。</exception>
    public async Task<PayrollPostingResult> RegisterPaymentAsync(PayrollPaymentInput input, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        var token = RequireToken(input.SubmissionToken);
        var date = input.PaymentDate ?? throw new DomainException("納付日（paymentDate）を指定してください。");
        if (input.Items.Any(i => i is null || i.Kind is null || i.Amount is null))
        {
            throw new DomainException("納付の明細（items）の種類（kind）と金額（amount）を指定してください。");
        }

        var items = input.Items.Select(i => new PayrollPaymentItem(i!.Kind!.Value, i.Amount!.Value)).ToList();
        PayrollJournalBuilder.Validate(items);
        var signature = PayrollJournalBuilder.Signature(date, items);
        if (await FindExistingAsync(token, PayrollPostingKind.Payment, signature, ct) is { } existing)
        {
            return existing;
        }

        var accounts = await AccountsAsync(ct);
        var payment = PayrollJournalBuilder.Payment(items, date, await numbers.NextAsync(DocumentType.Journal, ct), accounts);
        return await SaveAsync(PayrollPosting.ForPayment(token, signature, date, payment), signature, ct);
    }

    /// <summary>登録を取り消す（赤仕訳を作る）。すでに取り消し済みなら、新しく作らず、取り消し済みの結果を返す。</summary>
    /// <param name="token">送信番号。</param>
    /// <param name="kind">種類（給与の送信か、納付の送信か）。</param>
    /// <param name="date">赤仕訳の日付（null なら、元の仕訳と同じ日付）。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>取消の結果。</returns>
    /// <exception cref="NotFoundException">この送信番号の登録がない（種類が違う場合を含む）。</exception>
    /// <exception cref="ConcurrencyException">同時に別の取消があった。</exception>
    public async Task<PayrollCancelResult> CancelAsync(Guid token, PayrollPostingKind kind, DateOnly? date, CancellationToken ct = default)
    {
        var posting = await db.PayrollPostings
            .Include(p => p.JournalEntry!).ThenInclude(j => j.Lines)
            .Include(p => p.EmployerJournalEntry!).ThenInclude(j => j.Lines)
            .Include(p => p.CancelJournalEntry)
            .Include(p => p.CancelEmployerJournalEntry)
            .FirstOrDefaultAsync(p => p.Token == token && p.Kind == kind, ct)
            ?? throw NotFoundException.For<PayrollPosting>(token);
        if (posting.Status == PayrollPostingStatus.Cancelled)
        {
            return new PayrollCancelResult(token, CancelNumbers(posting), true);
        }

        // 仕訳番号は、取り消せることが分かってから使う。
        var prepared = new Dictionary<JournalEntry, string>();
        foreach (var entry in new[] { posting.JournalEntry, posting.EmployerJournalEntry }.OfType<JournalEntry>())
        {
            prepared[entry] = await numbers.NextAsync(DocumentType.Journal, ct);
        }

        posting.Cancel(j => j.Reverse(prepared[j], date ?? j.EntryDate, $"{j.Description}の取消（元 {j.EntryNumber}）"));
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException ex)
        {
            throw new ConcurrencyException("同時に別の取消がありました。もう一度、取消を送ってください。", ex);
        }

        return new PayrollCancelResult(token, CancelNumbers(posting), false);
    }

    /// <summary>登録の状態を返す。</summary>
    /// <param name="token">送信番号。</param>
    /// <param name="kind">種類（給与の送信か、納付の送信か）。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>状態。</returns>
    /// <exception cref="NotFoundException">この送信番号の登録がない（種類が違う場合を含む）。</exception>
    public async Task<PayrollPostingStatusView> GetAsync(Guid token, PayrollPostingKind kind, CancellationToken ct = default)
    {
        var posting = await db.PayrollPostings.AsNoTracking()
            .Include(p => p.JournalEntry)
            .Include(p => p.EmployerJournalEntry)
            .Include(p => p.CancelJournalEntry)
            .Include(p => p.CancelEmployerJournalEntry)
            .FirstOrDefaultAsync(p => p.Token == token && p.Kind == kind, ct)
            ?? throw NotFoundException.For<PayrollPosting>(token);
        return new PayrollPostingStatusView(
            token, posting.Kind.ToString(), posting.PayrollMonth?.ToString("yyyy-MM", CultureInfo.InvariantCulture), posting.PostingDate,
            posting.Status == PayrollPostingStatus.Cancelled, EntryNumbers(posting), CancelNumbers(posting));
    }

    /// <summary>記録を保存する。同時に同じ送信番号・同じ月が送られて先に保存されていたら、その結果を返すか、競合にする。</summary>
    /// <param name="posting">記録。</param>
    /// <param name="signature">送信の内容を表す文字列。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>登録の結果。</returns>
    private async Task<PayrollPostingResult> SaveAsync(PayrollPosting posting, string signature, CancellationToken ct)
    {
        db.PayrollPostings.Add(posting);
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (ex.InnerException?.Message is { } message
            && (message.Contains(TokenIndex, StringComparison.Ordinal) || message.Contains(MonthIndex, StringComparison.Ordinal)))
        {
            // 同じ送信番号が、ほぼ同時に届いて先に登録された（データベースは、送信番号と対象月のどちらの索引の違反を先に報告するか決まっていない）。
            // 同じ送信番号の登録があれば、内容を照らして返す。なければ、別の送信番号が同じ月を先に登録した。
            db.PayrollPostings.Remove(posting);
            return await FindExistingAsync(posting.Token, posting.Kind, signature, ct)
                ?? throw new ConcurrencyException("この月の給与は、他の送信が先に登録されました。やり直すときは、先に取り消してください。", ex);
        }

        return new PayrollPostingResult(posting.Token, EntryNumbers(posting), false);
    }

    /// <summary>同じ送信番号の登録があれば、内容を照らして結果を返す。なければ null。</summary>
    /// <param name="token">送信番号。</param>
    /// <param name="kind">種類。</param>
    /// <param name="signature">今回の送信の内容を表す文字列。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>登録済みの結果（なければ null）。</returns>
    /// <exception cref="ConcurrencyException">種類・内容が違う、または取り消し済みのとき。</exception>
    private async Task<PayrollPostingResult?> FindExistingAsync(Guid token, PayrollPostingKind kind, string signature, CancellationToken ct)
    {
        var existing = await db.PayrollPostings.AsNoTracking()
            .Include(p => p.JournalEntry)
            .Include(p => p.EmployerJournalEntry)
            .FirstOrDefaultAsync(p => p.Token == token, ct);
        if (existing is null)
        {
            return null;
        }

        // 送信番号が重なった（別の送信に同じ番号を付けた、送り側の不具合など）ときに、黙って「登録済み」にして落とさない。
        if (existing.Kind != kind || existing.Signature != signature)
        {
            throw new ConcurrencyException("この送信番号では、別の内容がすでに登録されています。送信番号を見直してください。");
        }

        if (existing.Status == PayrollPostingStatus.Cancelled)
        {
            throw new ConcurrencyException("この送信番号の登録は取り消されています。送り直すときは、新しい送信番号を使ってください。");
        }

        return new PayrollPostingResult(token, EntryNumbers(existing), true);
    }

    /// <summary>仕訳に使う勘定科目の Id を読み込む。</summary>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>勘定科目コードから Id を引く処理。</returns>
    private async Task<Func<string, int>> AccountsAsync(CancellationToken ct)
    {
        var codes = PayrollJournalBuilder.AccountCodes();
        var accounts = await db.Accounts.AsNoTracking().Where(a => codes.Contains(a.Code)).ToDictionaryAsync(a => a.Code, a => a.Id, ct);
        var missing = codes.Where(c => !accounts.ContainsKey(c)).ToList();
        return missing.Count == 0
            ? code => accounts[code]
            : throw new DomainException($"給与の仕訳に使う勘定科目（{string.Join("、", missing)}）がありません。");
    }

    /// <summary>仕訳の番号（主な仕訳、会社負担の仕訳の順）。</summary>
    /// <param name="posting">記録（仕訳を読み込み済み）。</param>
    /// <returns>仕訳の番号。</returns>
    private static List<string> EntryNumbers(PayrollPosting posting)
        => new[] { posting.JournalEntry, posting.EmployerJournalEntry }.OfType<JournalEntry>().Select(j => j.EntryNumber).ToList();

    /// <summary>取消の赤仕訳の番号（主な仕訳、会社負担の仕訳の順）。</summary>
    /// <param name="posting">記録（赤仕訳を読み込み済み）。</param>
    /// <returns>赤仕訳の番号（取り消していなければ空）。</returns>
    private static List<string> CancelNumbers(PayrollPosting posting)
        => new[] { posting.CancelJournalEntry, posting.CancelEmployerJournalEntry }.OfType<JournalEntry>().Select(j => j.EntryNumber).ToList();

    /// <summary>送信番号が空でない UUID かを確かめる。</summary>
    /// <param name="token">入力の送信番号。</param>
    /// <returns>確かめた送信番号。</returns>
    private static Guid RequireToken(Guid? token)
        => token is { } value && value != Guid.Empty
            ? value
            : throw new DomainException("送信番号（submissionToken）は、空でない UUID で必ず付けてください。");

    /// <summary>対象月（<c>yyyy-MM</c>）を、月の初日に直す。</summary>
    /// <param name="text">対象月の文字列。</param>
    /// <returns>月の初日。</returns>
    private static DateOnly ParseMonth(string? text)
        => text is not null && text.Length == 7
            && DateOnly.TryParseExact(text + "-01", "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var month)
            ? month
            : throw new DomainException("対象月（payrollMonth）は yyyy-MM の形で指定してください。");

    /// <summary>入力から金額を取り出す。足りない項目は断る。</summary>
    /// <param name="input">入力。</param>
    /// <returns>金額。</returns>
    private static PayrollAmounts ToAmounts(PayrollJournalInput input)
    {
        static decimal Need(decimal? value, string name) => value ?? throw new DomainException($"{name}を指定してください。");
        return new PayrollAmounts(
            Need(input.Gross, "総支給額（gross）"), Need(input.WithholdingTax, "源泉所得税（withholdingTax）"),
            Need(input.ResidentTax, "住民税（residentTax）"), Need(input.SocialInsuranceEmployee, "社会保険料の本人負担（socialInsuranceEmployee）"),
            Need(input.EmploymentInsuranceEmployee, "雇用保険料の本人負担（employmentInsuranceEmployee）"), Need(input.NetPay, "差引支給額（netPay）"),
            Need(input.SocialInsuranceEmployer, "社会保険料の会社負担（socialInsuranceEmployer）"),
            Need(input.LaborInsuranceEmployer, "労働保険料の会社負担（laborInsuranceEmployer）"));
    }
}
