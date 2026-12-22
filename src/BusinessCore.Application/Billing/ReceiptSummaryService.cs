using System.Globalization;
using BusinessCore.Application.Abstractions;
using BusinessCore.Application.Common;
using BusinessCore.Application.Reports;
using BusinessCore.Domain.Common;
using BusinessCore.Domain.Masters;
using Microsoft.EntityFrameworkCore;

namespace BusinessCore.Application.Billing;

/// <summary>入金集計の条件。</summary>
/// <param name="From">入金日の開始。</param>
/// <param name="To">入金日の終了。</param>
/// <param name="First">1段目の軸。</param>
/// <param name="Second">2段目の軸。なしは null。</param>
/// <param name="StaffCode">営業担当者の社員コード（得意先マスタの今の担当者。指定なしは全員）。</param>
/// <param name="CustomerCodeFrom">請求先コードの開始。</param>
/// <param name="CustomerCodeTo">請求先コードの終了。</param>
/// <param name="Compare">前年同期（入金日の範囲を1年前にずらした期間）の入金と比べるか。</param>
public sealed record ReceiptSummaryQuery(
    DateOnly From, DateOnly To, ReceiptSummaryAxis First, ReceiptSummaryAxis? Second = null,
    string? StaffCode = null, string? CustomerCodeFrom = null, string? CustomerCodeTo = null, bool Compare = false);

/// <summary>
/// 入金日の期間の入金を、選んだ軸（1〜2段）で集計する。金額は入金の明細の金額で、取消の赤伝（マイナス）を含めた純額。
/// 現金売りの入金も含めるので、売掛金残高一覧表の入金の列（同じ期間・同じ請求先）と合計が一致する。
/// </summary>
/// <param name="db">データベース。</param>
/// <param name="renderer">PDF を作る処理。</param>
public sealed class ReceiptSummaryService(IAppDbContext db, IReceiptSummaryRenderer renderer)
{
    /// <summary>軸の値がない行（担当者なし、口座なし）の並び順で最後にする文字。</summary>
    private const string LastKey = "\uFFFF";

    /// <summary>前年同期は、何年前の期間か。</summary>
    private const int PreviousYears = 1;

    /// <summary>集計の内容を作る。</summary>
    /// <param name="query">条件。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>集計。</returns>
    /// <exception cref="DomainException">条件が正しくないとき。</exception>
    public async Task<ReceiptSummaryModel> BuildAsync(ReceiptSummaryQuery query, CancellationToken ct = default)
    {
        Validate(query);
        var targets = await ReportTargets.LoadAsync(db, query.StaffCode, query.CustomerCodeFrom, query.CustomerCodeTo, ct);
        var period = new ReportPeriod(query.From, query.To);
        var categories = await ReceiptCategories.LoadAsync(db, ct);

        var facts = await LoadFactsAsync(period, targets, categories, ct);
        var previous = new List<Fact>();
        ReportPeriod? previousPeriod = null;
        if (query.Compare)
        {
            // 前年同期は、前年の期間の入金も読み、日付を1年進めて今の期間に重ねる（売上集計と同じ）。
            var before = period.YearsEarlier(PreviousYears);
            previousPeriod = before;
            previous = (await LoadFactsAsync(before, targets, categories, ct))
                .Select(f => f with { Date = ReportPeriod.Align(f.Date, PreviousYears), IsPrevious = true })
                // 2月29日などで1年ずらすと範囲の外に出る日は、今の期間に重ねない。
                .Where(f => f.Date >= period.From && f.Date <= period.To).ToList();
        }

        return Compose(query, targets.Description, facts, previous, previousPeriod);
    }

    /// <summary>集計を CSV にする。表計算ソフトで加工できるように、1段目と2段目の値を別の列にして、小計と合計の行は入れない。</summary>
    /// <param name="query">条件。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>CSV の中身。</returns>
    public async Task<byte[]> CreateCsvAsync(ReceiptSummaryQuery query, CancellationToken ct = default)
    {
        var model = await BuildAsync(query, ct);
        string[] header =
        [
            ReceiptSummaryModel.AxisName(model.First),
            .. model.Second is { } second ? (string[])[ReceiptSummaryModel.AxisName(second)] : [],
            "件数",
            "入金額",
            .. model.Compare ? (string[])["前年同期", "増減", "前年比（%）"] : [],
        ];

        string[] Cells(ReceiptSummaryAmounts a, decimal? previous, decimal? difference, decimal? ratio) =>
        [
            Csv.Number(a.Count),
            Csv.Number(a.Amount),
            .. model.Compare ? (string[])[Csv.Number(previous), Csv.Number(difference), Csv.Number(SalesSummaryComparison.Percent(ratio))] : [],
        ];

        var lines = model.Groups.SelectMany(g => model.Second is null
            ? [(string[])[Csv.Text(g.Label), .. Cells(g.Amounts, g.PreviousAmount, g.Difference, g.Ratio)]]
            : g.Rows.Select(r => (string[])[Csv.Text(g.Label), Csv.Text(r.Label), .. Cells(r.Amounts, r.PreviousAmount, r.Difference, r.Ratio)]));
        return Csv.Write(new[] { header }.Concat(lines));
    }

    /// <summary>集計を PDF にする。</summary>
    /// <param name="query">条件。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>PDF の中身。</returns>
    public async Task<byte[]> CreatePdfAsync(ReceiptSummaryQuery query, CancellationToken ct = default)
        => renderer.Render(await BuildAsync(query, ct));

    /// <summary>条件が正しいか確かめる。</summary>
    /// <param name="query">条件。</param>
    /// <exception cref="DomainException">条件が正しくないとき。</exception>
    private static void Validate(ReceiptSummaryQuery query)
    {
        ArgumentNullException.ThrowIfNull(query);
        if (query.From > query.To)
        {
            throw new DomainException("入金日の開始は、終了以前の日付にしてください。");
        }

        if (!Enum.IsDefined(query.First) || (query.Second is { } defined && !Enum.IsDefined(defined)))
        {
            throw new DomainException("軸の指定が正しくありません。");
        }

        if (query.Second is { } second && second == query.First)
        {
            throw new DomainException("1段目と2段目には、別の軸を選んでください。");
        }

        if (query.Compare && query.From.Year <= PreviousYears)
        {
            throw new DomainException("前年同期と比べられる入金日の範囲を指定してください。");
        }
    }

    /// <summary>読んだ元データから、集計の内容を組み立てる。</summary>
    /// <param name="query">条件。</param>
    /// <param name="description">絞り込みの説明（担当者・請求先の範囲）。</param>
    /// <param name="facts">今の期間の元データ。</param>
    /// <param name="previous">前年同期の元データ（日付は今の期間に重ねてある。比べないときは空）。</param>
    /// <param name="previousPeriod">前年同期の期間（比べないときは null）。</param>
    /// <returns>集計。</returns>
    private static ReceiptSummaryModel Compose(
        ReceiptSummaryQuery query, string description, List<Fact> facts, List<Fact> previous, ReportPeriod? previousPeriod)
    {
        var axes = new[] { query.First }.Concat(query.Second is { } s ? [s] : []).ToArray();

        // 金額は今の期間の分、前年同期は前年の分だけを合計する（前年だけにある行は、今の金額が0になる）。
        ReceiptSummaryRow Row(string label, IEnumerable<Fact> current, IEnumerable<Fact> before)
            => new(label, Sum(current), query.Compare ? before.Sum(f => f.Amount) : null);

        var groups = facts.Concat(previous).GroupBy(f => Key(axes[0], f)).OrderBy(g => g.Key.Sort, StringComparer.Ordinal)
            .Select(g =>
            {
                var group = Row(g.Key.Label, g.Where(f => !f.IsPrevious), g.Where(f => f.IsPrevious));
                return new ReceiptSummaryGroup(
                    group.Label,
                    group.Amounts,
                    axes.Length == 1
                        ? []
                        : g.GroupBy(f => Key(axes[1], f)).OrderBy(r => r.Key.Sort, StringComparer.Ordinal)
                            .Select(r => Row(r.Key.Label, r.Where(f => !f.IsPrevious), r.Where(f => f.IsPrevious)))
                            .ToList(),
                    group.PreviousAmount);
            })
            .ToList();

        return new ReceiptSummaryModel(
            query.From, query.To, description, query.First, query.Second, groups, Sum(facts),
            previousPeriod, query.Compare ? previous.Sum(f => f.Amount) : null);
    }

    /// <summary>
    /// 入金の明細を、集計の元データとして読む。請求先・口座の名称は、本体の問い合わせの結合で一緒に読む（Id の一覧を IN 句で渡さない）。
    /// 現金売りの入金も含める。赤伝の明細は金額がマイナスなので、取り消された入金は合計すると0になる。
    /// </summary>
    /// <param name="period">入金日の期間。</param>
    /// <param name="targets">請求先の絞り込み（EXISTS に使う問い合わせと、担当者の表示）。</param>
    /// <param name="categories">入金の区分の名称と並び順。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>元になるデータ。</returns>
    private async Task<List<Fact>> LoadFactsAsync(ReportPeriod period, ReportTargets targets, ReceiptCategories categories, CancellationToken ct)
    {
        var from = period.From;
        var to = period.To;
        var scope = targets.Scope(db.Customers);
        var receipts = db.Receipts.AsNoTracking().Where(r => r.ReceiptDate >= from && r.ReceiptDate <= to);
        if (scope is not null)
        {
            receipts = receipts.Where(r => scope.Any(c => c.Id == r.CustomerId));
        }

        // 口座は、銀行（支店）の名称と一緒に1つの問い合わせにして、左結合する。
        var bankAccounts = from a in db.BankAccounts.AsNoTracking()
                           join b in db.BankBranches.AsNoTracking() on a.BankBranchId equals b.Id
                           select new { a.Id, a.Code, b.BankName, b.BranchName, a.DepositType, a.AccountNumber };
        var loaded = await (
            from r in receipts
            from l in r.Lines
            join c in db.Customers.AsNoTracking() on r.CustomerId equals c.Id
            join a in bankAccounts on l.BankAccountId equals (int?)a.Id into accounts
            from account in accounts.DefaultIfEmpty()
            select new
            {
                r.Id, r.ReceiptDate, CustomerCode = c.Code, CustomerName = c.Name, c.StaffEmployeeId, l.Behavior, l.Amount,
                IsReversal = r.ReversalOfId != null,
                AccountCode = account == null ? null : account.Code, BankName = account == null ? null : account.BankName,
                BranchName = account == null ? null : account.BranchName, DepositType = account == null ? (DepositType?)null : account.DepositType,
                AccountNumber = account == null ? null : account.AccountNumber,
            }).ToListAsync(ct);

        return loaded.Select(l =>
        {
            var staff = targets.StaffById(l.StaffEmployeeId);
            return new Fact(
                l.Id, l.ReceiptDate, (l.CustomerCode, $"{l.CustomerCode} {l.CustomerName}"),
                staff is null ? (LastKey, "担当者なし") : (staff.Code, $"{staff.Code} {staff.Name}"),
                (categories.SortKey(l.Behavior), categories.Label(l.Behavior)),
                l.AccountCode is null
                    ? (LastKey, "口座なし")
                    : (l.AccountCode, ReceiptService.BankAccountLabel(l.AccountCode, l.BankName!, l.BranchName!, l.DepositType!.Value, l.AccountNumber!)),
                l.IsReversal ? -1 : 1, l.Amount);
        }).ToList();
    }

    /// <summary>行を軸の値で分けるための、並び順と表示。</summary>
    /// <param name="axis">軸。</param>
    /// <param name="fact">元のデータ。</param>
    /// <returns>並び順の文字列と表示。</returns>
    private static (string Sort, string Label) Key(ReceiptSummaryAxis axis, Fact fact) => axis switch
    {
        ReceiptSummaryAxis.Day => (fact.Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), fact.Date.ToString("yyyy/MM/dd", CultureInfo.InvariantCulture)),
        ReceiptSummaryAxis.Month => (fact.Date.ToString("yyyy-MM", CultureInfo.InvariantCulture), fact.Date.ToString("yyyy/MM", CultureInfo.InvariantCulture)),
        ReceiptSummaryAxis.Customer => fact.Customer,
        ReceiptSummaryAxis.Category => fact.Category,
        ReceiptSummaryAxis.BankAccount => fact.BankAccount,
        ReceiptSummaryAxis.Staff => fact.Staff,
        _ => throw new DomainException("軸の指定が正しくありません。"),
    };

    /// <summary>元のデータを合計する。</summary>
    /// <param name="facts">元のデータ。</param>
    /// <returns>合計。</returns>
    private static ReceiptSummaryAmounts Sum(IEnumerable<Fact> facts)
    {
        var list = facts as IReadOnlyCollection<Fact> ?? facts.ToList();
        // 入金の枚数は、同じ入金の明細が何行あっても1回だけ数える。
        return new ReceiptSummaryAmounts(list.DistinctBy(f => f.ReceiptId).Sum(f => f.Sign), list.Sum(f => f.Amount));
    }

    /// <summary>集計の元になる1件（入金の明細）。</summary>
    /// <param name="ReceiptId">入金の Id。</param>
    /// <param name="Date">入金日。</param>
    /// <param name="Customer">請求先の並び順と表示。</param>
    /// <param name="Staff">担当者の並び順と表示。</param>
    /// <param name="Category">区分の並び順と表示。</param>
    /// <param name="BankAccount">銀行口座の並び順と表示。</param>
    /// <param name="Sign">入金の枚数に数える値（通常の入金は1、赤伝は-1）。</param>
    /// <param name="Amount">入金額（赤伝の明細はもともとマイナス）。</param>
    /// <param name="IsPrevious">前年同期のデータか（日付は、今の期間に重ねるために1年進めてある）。</param>
    private sealed record Fact(
        int ReceiptId, DateOnly Date, (string Sort, string Label) Customer, (string Sort, string Label) Staff,
        (string Sort, string Label) Category, (string Sort, string Label) BankAccount, int Sign, decimal Amount, bool IsPrevious = false);
}
