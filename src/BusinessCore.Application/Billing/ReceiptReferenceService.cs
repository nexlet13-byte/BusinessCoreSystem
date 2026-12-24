using BusinessCore.Application.Abstractions;
using BusinessCore.Domain.Masters;
using Microsoft.EntityFrameworkCore;

namespace BusinessCore.Application.Billing;

/// <summary>入金の API が返す、請求先（入金の登録先）の1件。入金消込のバッチが、振込人名と金額で請求先を特定するために読む。</summary>
/// <param name="Id">得意先の Id。</param>
/// <param name="Code">得意先コード。</param>
/// <param name="Name">名称。</param>
/// <param name="NameKana">名称カナ（振込人名との照合に使う。未登録は空）。</param>
/// <param name="Aliases">人が確定した振込名義（振込人名。銀行の明細のとおりの形。バッチが、名称カナと同じ規則で正規化して比べる）。なければ空。</param>
/// <param name="Balance">入金残（円。最新の請求書の今回請求額 − 請求後の入金。請求がなければ 0）。</param>
public sealed record BillingPartyItem(int Id, string Code, string Name, string NameKana, IReadOnlyList<string> Aliases, long Balance);

/// <summary>入金の API が返す、自社の銀行口座の1件。入金明細の口座（銀行コード・支店コード・口座番号）から、自社の口座を引き当てるために読む。</summary>
/// <param name="Id">口座の Id。</param>
/// <param name="Code">口座コード。</param>
/// <param name="BankCode">銀行コード（4桁）。</param>
/// <param name="BankName">銀行名。</param>
/// <param name="BranchCode">支店コード（3桁）。</param>
/// <param name="BranchName">支店名。</param>
/// <param name="DepositType">預金の種別。</param>
/// <param name="AccountNumber">口座番号。</param>
/// <param name="HolderName">口座名義。</param>
public sealed record BankAccountItem(
    int Id, string Code, string BankCode, string BankName, string BranchCode, string BranchName, DepositType DepositType, string AccountNumber, string HolderName);

/// <summary>入金の API が返す、入金の明細の区分の1件。登録する入金の明細（振込・手数料）の区分の Id を、扱い（<c>Behavior</c>）から引き当てるために読む。</summary>
/// <param name="Id">区分の Id。</param>
/// <param name="Code">区分のコード。</param>
/// <param name="Name">区分の名称。</param>
/// <param name="Behavior">区分の扱い（12=振込、17=手数料 など）。</param>
public sealed record ReceiptCategoryItem(int Id, string Code, string Name, LineBehavior Behavior);

/// <summary>
/// 入金の API の、参照用の一覧。外部のプログラム（入金消込のバッチ）が、請求先と自社の口座を読むために使う。
/// 入金残は、入金残一覧と同じ求め方（<see cref="ReceiptBalanceListService"/>）。
/// </summary>
/// <param name="db">データベース。</param>
/// <param name="balanceList">入金残一覧。</param>
/// <param name="timeProvider">今日の日付を決める時計。</param>
public sealed class ReceiptReferenceService(IAppDbContext db, ReceiptBalanceListService balanceList, TimeProvider timeProvider)
{
    /// <summary>
    /// 入金を登録できる請求先の一覧を返す（コード順）。入金の登録と同じ条件（<c>BillingCustomers</c>）の、掛売りの請求先。
    /// 取引をやめた（無効の）得意先は、入金残が残っている間だけ含める（支払いは続くため）。
    /// 入金残は、入金が多すぎた場合などにマイナスになる。まだ締めていない売上は入金残に入らない。
    /// </summary>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>請求先の一覧。</returns>
    public async Task<IReadOnlyList<BillingPartyItem>> BillingPartiesAsync(CancellationToken ct = default)
    {
        var model = await balanceList.BuildAsync(new ReceiptBalanceQuery(timeProvider.Today(), OutstandingOnly: false), ct);
        var balances = model.Rows.ToDictionary(r => r.CustomerCode, r => r.Remaining, StringComparer.Ordinal);
        // 入金を登録できる相手と同じ条件（後から請求先を付けた得意先でも、残高が残っている間は含める）。
        var customers = await BillingCustomers.Query(db).AsNoTracking()
            .OrderBy(c => c.Code)
            .Select(c => new { c.Id, c.Code, c.Name, c.NameKana, c.IsActive })
            .ToListAsync(ct);
        var aliases = (await db.CustomerPayerAliases.AsNoTracking().OrderBy(a => a.PayerName).Select(a => new { a.CustomerId, a.PayerName }).ToListAsync(ct))
            .GroupBy(a => a.CustomerId).ToDictionary(g => g.Key, g => (IReadOnlyList<string>)g.Select(a => a.PayerName).ToList());
        return customers
            .Where(c => c.IsActive || balances.GetValueOrDefault(c.Code) != 0)
            .Select(c => new BillingPartyItem(
                c.Id, c.Code, c.Name, c.NameKana ?? string.Empty, aliases.GetValueOrDefault(c.Id) ?? [],
                (long)decimal.Round(balances.GetValueOrDefault(c.Code), MidpointRounding.AwayFromZero)))
            .ToList();
    }

    /// <summary>入金の明細に使える、有効な区分の一覧を返す（コード順）。</summary>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>区分の一覧。</returns>
    public async Task<IReadOnlyList<ReceiptCategoryItem>> ReceiptCategoriesAsync(CancellationToken ct = default)
        => await db.LineCategories.AsNoTracking()
            .Where(c => c.SlipKind == SlipKind.Receipt && c.IsActive)
            .OrderBy(c => c.Code)
            .Select(c => new ReceiptCategoryItem(c.Id, c.Code, c.Name, c.Behavior))
            .ToListAsync(ct);

    /// <summary>入金の振込先に選べる、有効な自社の銀行口座の一覧を返す（口座コード順）。</summary>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>口座の一覧。</returns>
    public async Task<IReadOnlyList<BankAccountItem>> BankAccountsAsync(CancellationToken ct = default)
        => await (
            from a in db.BankAccounts.AsNoTracking()
            join b in db.BankBranches.AsNoTracking() on a.BankBranchId equals b.Id
            where a.IsActive
            orderby a.Code
            select new BankAccountItem(a.Id, a.Code, b.BankCode, b.BankName, b.BranchCode, b.BranchName, a.DepositType, a.AccountNumber, a.HolderName))
            .ToListAsync(ct);
}
