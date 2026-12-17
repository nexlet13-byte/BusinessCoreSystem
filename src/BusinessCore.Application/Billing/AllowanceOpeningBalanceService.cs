using System.ComponentModel.DataAnnotations;
using BusinessCore.Application.Abstractions;
using BusinessCore.Application.Common;
using BusinessCore.Domain.Accounting;
using BusinessCore.Domain.Billing;
using BusinessCore.Domain.Common;
using Microsoft.EntityFrameworkCore;

namespace BusinessCore.Application.Billing;

/// <summary>貸倒引当金の開始残高の入力内容。</summary>
public sealed class AllowanceOpeningInput
{
    /// <summary>切替日（月末）。</summary>
    [Display(Name = "切替日")]
    [Required(ErrorMessage = "{0}を入力してください。")]
    [DataType(DataType.Date)]
    public DateOnly? CutoverDate { get; set; }

    /// <summary>引き継ぐ貸倒引当金の残高。</summary>
    [Display(Name = "貸倒引当金の残高")]
    [Required(ErrorMessage = "{0}を入力してください。")]
    [Range(typeof(decimal), "1", "999999999999", ErrorMessage = "{0}は{1}〜{2}で入力してください。")]
    public decimal? Amount { get; set; }
}

/// <summary>貸倒引当金の開始残高の一覧の1行。</summary>
/// <param name="Id">開始残高の Id。</param>
/// <param name="CutoverDate">切替日。</param>
/// <param name="Amount">金額。</param>
/// <param name="Status">状態。</param>
/// <param name="JournalNumber">仕訳番号。</param>
/// <param name="RowVersion">行バージョン。</param>
public sealed record AllowanceOpeningItem(
    int Id, DateOnly CutoverDate, decimal Amount, OpeningBalanceStatus Status, string? JournalNumber, string RowVersion);

/// <summary>
/// 貸倒引当金の開始残高。前のシステムから引き継ぐ残高を、借方 開始残高／貸方 貸倒引当金の仕訳にする。
/// 貸倒引当金の残高は仕訳から求めるので、登録すると設定の「設定前の残高」や貸倒れの取崩しの上限に入る。
/// </summary>
/// <param name="db">データベース。</param>
/// <param name="numbers">伝票番号の採番。</param>
public sealed class AllowanceOpeningBalanceService(IAppDbContext db, IDocumentNumberGenerator numbers)
{
    /// <summary>開始残高の一覧を、新しい順で返す（取り消したものを含む）。</summary>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>一覧。</returns>
    public async Task<IReadOnlyList<AllowanceOpeningItem>> ListAsync(CancellationToken ct = default)
        => (await db.AllowanceOpeningBalances.AsNoTracking().Include(b => b.JournalEntry)
                .OrderByDescending(b => b.CutoverDate).ThenByDescending(b => b.Id).ToListAsync(ct))
            .Select(b => new AllowanceOpeningItem(
                b.Id, b.CutoverDate, b.Amount, b.Status, b.JournalEntry?.EntryNumber, Convert.ToBase64String(b.RowVersion)))
            .ToList();

    /// <summary>登録画面の切替日の初期値。売掛金の開始残高の切替日（有効なもののうち最後）で、なければ null。</summary>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>切替日。</returns>
    public async Task<DateOnly?> DefaultCutoverDateAsync(CancellationToken ct = default)
        => await db.OpeningBalances.AsNoTracking()
            .Where(o => o.Status == OpeningBalanceStatus.Active)
            .Select(o => (DateOnly?)o.CutoverDate).MaxAsync(ct);

    /// <summary>開始残高を登録する。戻り値は開始残高の Id。</summary>
    /// <param name="input">入力内容。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>登録した開始残高の Id。</returns>
    public async Task<int> CreateAsync(AllowanceOpeningInput input, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        var cutover = input.CutoverDate ?? throw new DomainException("切替日を入力してください。");
        var amount = input.Amount ?? throw new DomainException("貸倒引当金の残高を入力してください。");

        if (await db.AllowanceOpeningBalances.AnyAsync(b => b.Status == OpeningBalanceStatus.Active, ct))
        {
            throw new DomainException("貸倒引当金の開始残高はすでに登録されています。やり直すときは、取り消してから登録してください。");
        }

        // 切替日以降の設定は、開始残高なしで「設定前の残高」を求めているので、先に取り消してもらう。
        // 最後の有効な設定を、保存の条件に入れる（同時に設定が登録されたら保存させない）。
        var latest = await db.AllowanceProvisions
            .Where(p => p.Status == AllowanceProvisionStatus.Active)
            .OrderByDescending(p => p.AsOfDate).FirstOrDefaultAsync(ct);
        if (latest is not null)
        {
            if (latest.AsOfDate >= cutover)
            {
                throw new DomainException($"{cutover:yyyy/MM/dd} 以降の月末（{latest.AsOfDate:yyyy/MM/dd}）に、貸倒引当金の設定があります。先にその設定を取り消してください。");
            }

            db.MarkModified(latest);
        }

        var accounts = await AccountsAsync(ct);
        var number = await numbers.NextAsync(DocumentType.Journal, ct);
        var balance = AllowanceOpeningBalance.Register(
            cutover, amount,
            value => JournalEntry.Create(number, cutover, "貸倒引当金の開始残高",
            [
                JournalLine.OfDebit(accounts[SystemAccountCodes.OpeningBalance], value),
                JournalLine.OfCredit(accounts[SystemAccountCodes.AllowanceForDoubtfulAccounts], value),
            ]));

        db.AllowanceOpeningBalances.Add(balance);
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (ex.InnerException?.Message.Contains("IX_AllowanceOpeningBalances_Active", StringComparison.Ordinal) == true)
        {
            throw new DomainException("貸倒引当金の開始残高は、他のユーザーが先に登録しました。一覧を確認してください。");
        }
        catch (DbUpdateConcurrencyException ex)
        {
            throw new ConcurrencyException("他のユーザーが先に貸倒引当金を設定しました。画面を開き直してから、もう一度操作してください。", ex);
        }

        return balance.Id;
    }

    /// <summary>開始残高を取り消す。</summary>
    /// <param name="id">開始残高の Id。</param>
    /// <param name="rowVersion">画面を開いた時点の行バージョン。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>非同期の処理。</returns>
    public async Task CancelAsync(int id, string rowVersion, CancellationToken ct = default)
    {
        var balance = await db.AllowanceOpeningBalances
            .Include(b => b.JournalEntry!).ThenInclude(j => j.Lines)
            .SingleOrDefaultAsync(b => b.Id == id, ct)
            ?? throw NotFoundException.For<AllowanceOpeningBalance>(id);
        if (balance.Status != OpeningBalanceStatus.Active)
        {
            // 仕訳番号を使う前に確かめる（欠番を作らない）。
            throw new DomainException("この開始残高は取り消し済みです。");
        }

        var latest = await db.AllowanceProvisions
            .Where(p => p.Status == AllowanceProvisionStatus.Active)
            .OrderByDescending(p => p.AsOfDate).FirstOrDefaultAsync(ct);
        if (latest is not null)
        {
            if (latest.AsOfDate >= balance.CutoverDate)
            {
                throw new DomainException($"{balance.CutoverDate:yyyy/MM/dd} 以降の月末（{latest.AsOfDate:yyyy/MM/dd}）に、貸倒引当金の設定があります。先にその設定を取り消してください。");
            }

            db.MarkModified(latest);
        }

        if (await AllowanceBalance.MinimumFromAsync(db, balance.CutoverDate, ct) - balance.Amount < 0)
        {
            // 開始残高を取り消すと、これ以降に登録された貸倒れの取崩しが、残高を超えてしまう。
            throw new DomainException("この開始残高の貸倒引当金を、貸倒れの入金で取り崩しています。先にその入金を取り消してください。");
        }

        var number = await numbers.NextAsync(DocumentType.Journal, ct);
        balance.Cancel(j => j.Reverse(number, balance.CutoverDate, $"貸倒引当金の開始残高の取消（元 {j.EntryNumber}）"));
        db.SetOriginalRowVersion(balance, rowVersion);

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException ex)
        {
            throw new ConcurrencyException("他のユーザーが先に更新しました。画面を開き直してから、もう一度操作してください。", ex);
        }
    }

    /// <summary>仕訳に使う勘定科目（開始残高・貸倒引当金）の Id を読み込む。</summary>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>勘定科目コードと Id。</returns>
    private async Task<Dictionary<string, int>> AccountsAsync(CancellationToken ct)
    {
        var accounts = await db.Accounts.AsNoTracking()
            .Where(a => a.Code == SystemAccountCodes.OpeningBalance || a.Code == SystemAccountCodes.AllowanceForDoubtfulAccounts)
            .ToDictionaryAsync(a => a.Code, a => a.Id, ct);
        return accounts.Count == 2
            ? accounts
            : throw new DomainException("貸倒引当金の開始残高に使う勘定科目（開始残高・貸倒引当金）がありません。");
    }
}
