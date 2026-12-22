using System.Globalization;
using BusinessCore.Application.Abstractions;
using BusinessCore.Application.Common;
using BusinessCore.Application.Reports;
using BusinessCore.Domain.Common;
using BusinessCore.Domain.Masters;
using Microsoft.EntityFrameworkCore;

namespace BusinessCore.Application.Sales;

/// <summary>売上集計の条件。</summary>
/// <param name="From">売上日の開始。</param>
/// <param name="To">売上日の終了。</param>
/// <param name="First">1段目の軸。</param>
/// <param name="Second">2段目の軸。なしは null。</param>
/// <param name="StaffCode">売上伝票の担当者の社員コード（指定なしは全員）。</param>
/// <param name="CustomerCodeFrom">得意先コードの開始。</param>
/// <param name="CustomerCodeTo">得意先コードの終了。</param>
/// <param name="Compare">前年同期（売上日の範囲を1年前にずらした期間）の売上と比べるか。</param>
public sealed record SalesSummaryQuery(
    DateOnly From, DateOnly To, SalesSummaryAxis First, SalesSummaryAxis? Second = null,
    string? StaffCode = null, string? CustomerCodeFrom = null, string? CustomerCodeTo = null, bool Compare = false);

/// <summary>
/// 売上日の期間の売上を、選んだ軸（1〜2段）で集計する。値引き・返品・赤伝・金額調整を含めた純売上で、
/// 金額は売上の仕訳と同じ税抜を基本にし、消費税と税込も出す。
/// </summary>
/// <param name="db">データベース。</param>
/// <param name="renderer">PDF を作る処理。</param>
public sealed class SalesSummaryService(IAppDbContext db, ISalesSummaryRenderer renderer)
{
    /// <summary>軸の値がない行（担当者なし、部署なし、商品なし）の並び順で最後にする文字。</summary>
    private const string LastKey = "\uFFFF";

    /// <summary>前年同期は、何年前の期間か。</summary>
    private const int PreviousYears = 1;

    /// <summary>集計の内容を作る。</summary>
    /// <param name="query">条件。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>集計。</returns>
    public async Task<SalesSummaryModel> BuildAsync(SalesSummaryQuery query, CancellationToken ct = default)
        => (await BuildManyAsync([query], ct))[0];

    /// <summary>
    /// 軸だけが違う複数の集計を、売上の元データを1回ずつ読んで作る（ダッシュボードのように、同じ期間を月別・得意先別・商品別で並べるとき用）。
    /// 1つずつ <see cref="BuildAsync"/> で作るのと同じ結果になる。
    /// </summary>
    /// <param name="queries">条件の一覧。売上日の範囲・担当者・得意先の範囲は、すべて同じにする（軸と前年同期の指定だけが違ってよい）。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>集計の一覧（条件と同じ順）。</returns>
    /// <exception cref="DomainException">条件が正しくないとき。</exception>
    public async Task<IReadOnlyList<SalesSummaryModel>> BuildManyAsync(IReadOnlyList<SalesSummaryQuery> queries, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(queries);
        if (queries.Count == 0)
        {
            return [];
        }

        var head = queries[0];
        foreach (var query in queries)
        {
            Validate(query);
            if (query.From != head.From || query.To != head.To || query.StaffCode != head.StaffCode
                || query.CustomerCodeFrom != head.CustomerCodeFrom || query.CustomerCodeTo != head.CustomerCodeTo)
            {
                throw new ArgumentException("まとめて作る集計は、売上日の範囲・担当者・得意先の範囲を同じにしてください。", nameof(queries));
            }
        }

        // 担当者は、売上伝票に付いている担当者で絞る（得意先マスタの今の担当者ではない）ので、コードの範囲だけを読み込む。
        var targets = await ReportTargets.LoadAsync(db, null, head.CustomerCodeFrom, head.CustomerCodeTo, ct, "得意先");
        var staff = await ReportTargets.FindStaffAsync(db, head.StaffCode, ct);
        var period = new ReportPeriod(head.From, head.To);
        ReportPeriod? previousPeriod = queries.Any(q => q.Compare) ? period.YearsEarlier(PreviousYears) : null;

        // 元データは、（明細ごとか、前年同期か）の組ごとに1回だけ読み、条件の間で使い回す。
        var loaded = new Dictionary<(bool ByProduct, bool Previous), List<Fact>>();
        foreach (var key in queries.Select(q => (ByProduct: UsesProduct(q), Previous: q.Compare)).Distinct())
        {
            // TryAdd は引数を先に評価するので、読み済みかを確かめてから読む（同じ元データを読み直さない）。
            if (!loaded.ContainsKey((key.ByProduct, false)))
            {
                loaded[(key.ByProduct, false)] = await LoadFactsAsync(period, targets.Scope(db.Customers), staff?.Id, key.ByProduct, ct);
            }

            if (key.Previous && previousPeriod is { } before && !loaded.ContainsKey((key.ByProduct, true)))
            {
                // 前年同期は、前年の期間の売上も読み、日付を1年進めて今の期間に重ねる。
                // こうすると、日・月の軸も、文字列で突き合わせずに今までの軸の関数でそのまま同じ行になる。
                loaded[(key.ByProduct, true)] = (await LoadFactsAsync(before, targets.Scope(db.Customers), staff?.Id, key.ByProduct, ct))
                    .Select(f => f with { Date = ReportPeriod.Align(f.Date, PreviousYears), IsPrevious = true })
                    // 2月29日などで1年ずらすと範囲の外に出る日（前年の2/28が今の2/29始まりの期間より前になる）は、今の期間に重ねない。
                    .Where(f => f.Date >= period.From && f.Date <= period.To).ToList();
            }
        }

        var axes = queries.SelectMany(q => new[] { q.First }.Concat(q.Second is { } second ? [second] : [])).ToHashSet();
        var names = await Names.LoadAsync(db, axes, ct);
        var description = string.Join("　", new[]
        {
            staff is null ? null : $"担当者：{staff.Code} {staff.Name}",
            targets.Description.Length == 0 ? null : targets.Description,
        }.OfType<string>());

        return [.. queries.Select(q =>
        {
            var byProduct = UsesProduct(q);
            var previous = q.Compare ? loaded[(byProduct, true)] : [];
            return Compose(q, description, loaded[(byProduct, false)], previous, q.Compare ? previousPeriod : null, names);
        })];
    }

    /// <summary>条件が正しいか確かめる。</summary>
    /// <param name="query">条件。</param>
    /// <exception cref="DomainException">条件が正しくないとき。</exception>
    private static void Validate(SalesSummaryQuery query)
    {
        ArgumentNullException.ThrowIfNull(query);
        if (query.From > query.To)
        {
            throw new DomainException("売上日の開始は、終了以前の日付にしてください。");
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
            throw new DomainException("前年同期と比べられる売上日の範囲を指定してください。");
        }
    }

    /// <summary>明細ごとに読む集計か（商品の軸があるとき）。</summary>
    /// <param name="query">条件。</param>
    /// <returns>明細ごとに読むなら true。</returns>
    private static bool UsesProduct(SalesSummaryQuery query) => query.First == SalesSummaryAxis.Product || query.Second == SalesSummaryAxis.Product;

    /// <summary>読んだ元データから、集計の内容を組み立てる。</summary>
    /// <param name="query">条件。</param>
    /// <param name="description">絞り込みの説明（担当者・得意先の範囲）。</param>
    /// <param name="facts">今の期間の元データ。</param>
    /// <param name="previous">前年同期の元データ（日付は今の期間に重ねてある。比べないときは空）。</param>
    /// <param name="previousPeriod">前年同期の期間（比べないときは null）。</param>
    /// <param name="names">マスタの名称。</param>
    /// <returns>集計。</returns>
    private static SalesSummaryModel Compose(
        SalesSummaryQuery query, string description, List<Fact> facts, List<Fact> previous, ReportPeriod? previousPeriod, Names names)
    {
        var byProduct = UsesProduct(query);
        var axes = new[] { query.First }.Concat(query.Second is { } s ? [s] : []).ToArray();

        // 金額は今の期間の分、前年同期は前年の分だけを合計する（前年だけにある行は、今の金額が0になる）。
        SalesSummaryRow Row(string label, IEnumerable<Fact> current, IEnumerable<Fact> before)
            => new(label, Sum(current, byProduct), query.Compare ? before.Sum(f => f.Amount) : null);

        var groups = facts.Concat(previous).GroupBy(f => Key(axes[0], f, names)).OrderBy(g => g.Key.Sort, StringComparer.Ordinal)
            .Select(g =>
            {
                var group = Row(g.Key.Label, g.Where(f => !f.IsPrevious), g.Where(f => f.IsPrevious));
                return new SalesSummaryGroup(
                    group.Label,
                    group.Amounts,
                    axes.Length == 1
                        ? []
                        : g.GroupBy(f => Key(axes[1], f, names)).OrderBy(r => r.Key.Sort, StringComparer.Ordinal)
                            .Select(r => Row(r.Key.Label, r.Where(f => !f.IsPrevious), r.Where(f => f.IsPrevious)))
                            .ToList(),
                    group.PreviousAmount);
            })
            .ToList();

        return new SalesSummaryModel(
            query.From, query.To, description, query.First, query.Second, groups, Sum(facts, byProduct), !byProduct, byProduct,
            previousPeriod, query.Compare ? previous.Sum(f => f.Amount) : null);
    }

    /// <summary>集計を CSV にする。表計算ソフトで加工できるように、1段目と2段目の値を別の列にして、小計と合計の行は入れない。</summary>
    /// <param name="query">条件。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>CSV の中身。</returns>
    public async Task<byte[]> CreateCsvAsync(SalesSummaryQuery query, CancellationToken ct = default)
    {
        var model = await BuildAsync(query, ct);
        string[] header =
        [
            SalesSummaryModel.AxisName(model.First),
            .. model.Second is { } second ? (string[])[SalesSummaryModel.AxisName(second)] : [],
            "伝票数",
            .. model.ShowsQuantity ? (string[])["数量（基本単位）"] : [],
            "売上（税抜）",
            .. model.ShowsTax ? (string[])["消費税", "売上（税込）"] : [],
            .. model.Compare ? (string[])["前年同期", "増減", "前年比（%）"] : [],
        ];

        string[] Cells(SalesSummaryAmounts a, decimal? previous, decimal? difference, decimal? ratio) =>
        [
            Csv.Number(a.Count),
            .. model.ShowsQuantity ? (string[])[Csv.Number(a.Quantity)] : [],
            Csv.Number(a.Amount),
            .. model.ShowsTax ? (string[])[Csv.Number(a.Tax), Csv.Number(a.AmountWithTax)] : [],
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
    public async Task<byte[]> CreatePdfAsync(SalesSummaryQuery query, CancellationToken ct = default)
        => renderer.Render(await BuildAsync(query, ct));

    /// <summary>
    /// 売上の元になるデータを読む。商品の軸がなければ伝票ごとに1件（伝票の金額と税額）、あれば明細ごとに1件にする。
    /// 売上日がある伝票を対象にする（未検収・出荷取消は売上日がない）。赤伝は金額がマイナスなので、取り消された売上は合計すると0になる。
    /// </summary>
    /// <param name="period">売上日の期間。</param>
    /// <param name="scope">条件に合う得意先の問い合わせ（EXISTS に使う）。指定なしは null。</param>
    /// <param name="staffId">絞り込む担当者の Id。指定なしは null。</param>
    /// <param name="byProduct">明細ごとに読むか。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>元になるデータ。</returns>
    private async Task<List<Fact>> LoadFactsAsync(
        ReportPeriod period, IQueryable<Customer>? scope, int? staffId, bool byProduct, CancellationToken ct)
    {
        var from = period.From;
        var to = period.To;
        var slips = db.SalesSlips.AsNoTracking()
            .Where(s => s.SalesDate >= from && s.SalesDate <= to);
        if (staffId is { } sid)
        {
            slips = slips.Where(s => s.StaffEmployeeId == sid);
        }

        if (scope is not null)
        {
            slips = slips.Where(s => scope.Any(c => c.Id == s.CustomerId));
        }

        if (!byProduct)
        {
            return (await slips.Select(s => new
            {
                s.Id, SalesDate = s.SalesDate!.Value, s.CustomerId, s.BillingCustomerId, s.StaffEmployeeId, s.DepartmentId,
                s.AmountExcludingTax, s.TaxAmount, IsReversal = s.ReversalOfId != null,
            }).ToListAsync(ct))
                .Select(s => new Fact(
                    s.Id, s.SalesDate, s.CustomerId, s.BillingCustomerId, s.StaffEmployeeId, s.DepartmentId, null,
                    s.IsReversal ? -1 : 1, 0m, s.AmountExcludingTax, s.TaxAmount))
                .ToList();
        }

        // 商品の軸があるときは、明細の税抜金額を使う（税額は伝票ごとに決まるので、明細には割り振らない）。
        return (await (
            from s in slips
            from l in s.Lines
            select new
            {
                s.Id, SalesDate = s.SalesDate!.Value, s.CustomerId, s.BillingCustomerId, s.StaffEmployeeId, s.DepartmentId,
                l.ProductId, l.Behavior, l.Quantity, l.ConversionQuantity, l.Amount, IsReversal = s.ReversalOfId != null,
            }).ToListAsync(ct))
            .Select(l => new Fact(
                l.Id, l.SalesDate, l.CustomerId, l.BillingCustomerId, l.StaffEmployeeId, l.DepartmentId, l.ProductId,
                l.IsReversal ? -1 : 1, SignedQuantity(l.Behavior, l.Quantity * l.ConversionQuantity), l.Amount, 0m))
            .ToList();
    }

    /// <summary>
    /// 集計に使う数量（基本単位）。返品は、伝票では数量がプラスで金額だけがマイナスなので、数量もマイナスにして、売った数量から引く。
    /// 値引き・割戻し・送料・諸口・調整の行は、物の数量ではないので数えない。赤伝の明細は、数量がもともとマイナスで保存されている。
    /// </summary>
    /// <param name="behavior">区分の扱い。</param>
    /// <param name="baseQuantity">伝票に保存した基本単位の数量。</param>
    /// <returns>集計に使う数量。</returns>
    internal static decimal SignedQuantity(LineBehavior behavior, decimal baseQuantity) => behavior switch
    {
        LineBehavior.Normal or LineBehavior.Sample => baseQuantity,
        LineBehavior.Return => -baseQuantity,
        _ => 0m,
    };

    /// <summary>行を軸の値で分けるための、並び順と表示。</summary>
    /// <param name="axis">軸。</param>
    /// <param name="fact">元のデータ。</param>
    /// <param name="names">マスタの名称。</param>
    /// <returns>並び順の文字列と表示。</returns>
    private static (string Sort, string Label) Key(SalesSummaryAxis axis, Fact fact, Names names) => axis switch
    {
        SalesSummaryAxis.Day => (fact.Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), fact.Date.ToString("yyyy/MM/dd", CultureInfo.InvariantCulture)),
        SalesSummaryAxis.Month => (fact.Date.ToString("yyyy-MM", CultureInfo.InvariantCulture), fact.Date.ToString("yyyy/MM", CultureInfo.InvariantCulture)),
        SalesSummaryAxis.Customer => names.Customer(fact.CustomerId),
        SalesSummaryAxis.BillingCustomer => names.Customer(fact.BillingCustomerId),
        SalesSummaryAxis.Staff => names.Staff(fact.StaffId),
        SalesSummaryAxis.Department => names.Department(fact.DepartmentId),
        SalesSummaryAxis.Product => names.Product(fact.ProductId),
        _ => throw new DomainException("軸の指定が正しくありません。"),
    };

    /// <summary>元のデータを合計する。</summary>
    /// <param name="facts">元のデータ。</param>
    /// <param name="byProduct">明細ごとのデータか（数量を出す集計か）。</param>
    /// <returns>合計。</returns>
    private static SalesSummaryAmounts Sum(IEnumerable<Fact> facts, bool byProduct)
    {
        var list = facts as IReadOnlyCollection<Fact> ?? facts.ToList();
        // 伝票数は、同じ伝票の明細が何行あっても1回だけ数える。
        var count = list.DistinctBy(f => f.SlipId).Sum(f => f.Sign);
        // 数量は、商品が1つだけのときに限って意味がある（単位が違う商品を足さない）。商品のない行（送料・諸口など）は数えない。
        var quantity = byProduct && list.All(f => f.ProductId is not null) && list.Select(f => f.ProductId).Distinct().Count() <= 1
            ? list.Sum(f => f.Quantity)
            : (decimal?)null;
        return new SalesSummaryAmounts(count, quantity, list.Sum(f => f.Amount), list.Sum(f => f.Tax));
    }

    /// <summary>集計の元になる1件（伝票、または伝票の明細）。</summary>
    /// <param name="SlipId">伝票の Id。</param>
    /// <param name="Date">売上日。</param>
    /// <param name="CustomerId">得意先の Id。</param>
    /// <param name="BillingCustomerId">請求先の Id。</param>
    /// <param name="StaffId">担当者の Id。</param>
    /// <param name="DepartmentId">部署の Id。</param>
    /// <param name="ProductId">商品の Id（明細ごとのデータだけ）。</param>
    /// <param name="Sign">伝票数に数える値（通常の伝票は1、赤伝は-1）。</param>
    /// <param name="Quantity">数量（基本単位。赤伝の明細はもともとマイナス）。</param>
    /// <param name="Amount">売上（税抜。赤伝の明細はもともとマイナス）。</param>
    /// <param name="Tax">消費税（赤伝はもともとマイナス）。</param>
    /// <param name="IsPrevious">前年同期のデータか（日付は、今の期間に重ねるために1年進めてある）。</param>
    private sealed record Fact(
        int SlipId, DateOnly Date, int CustomerId, int BillingCustomerId, int? StaffId, int? DepartmentId, int? ProductId,
        int Sign, decimal Quantity, decimal Amount, decimal Tax, bool IsPrevious = false);

    /// <summary>軸の値の名称（得意先・担当者・部署・商品）。</summary>
    private sealed class Names
    {
        /// <summary>得意先。</summary>
        private Dictionary<int, (string Code, string Name)> _customers = [];

        /// <summary>社員。</summary>
        private Dictionary<int, (string Code, string Name)> _employees = [];

        /// <summary>部署。</summary>
        private Dictionary<int, (string Code, string Name)> _departments = [];

        /// <summary>商品。</summary>
        private Dictionary<int, (string Code, string Name)> _products = [];

        /// <summary>
        /// 集計の軸に使うマスタの名称を、コードと名称の列だけ読む。軸に使わないマスタは読まない。
        /// 取引の問い合わせに EXISTS でつないで「出てくる分だけ」に絞るより、小さなマスタを全件読むほうが読み取りが少ない
        /// （実行計画で確かめた。04-database.md の「名称の引き当て」を参照）。
        /// </summary>
        /// <param name="db">データベース。</param>
        /// <param name="axes">集計に使う軸。</param>
        /// <param name="ct">キャンセル通知。</param>
        /// <returns>名称。</returns>
        public static async Task<Names> LoadAsync(IAppDbContext db, HashSet<SalesSummaryAxis> axes, CancellationToken ct)
        {
            return new Names
            {
                _customers = axes.Contains(SalesSummaryAxis.Customer) || axes.Contains(SalesSummaryAxis.BillingCustomer)
                    ? (await db.Customers.AsNoTracking().Select(c => new { c.Id, c.Code, c.Name }).ToListAsync(ct)).ToDictionary(c => c.Id, c => (c.Code, c.Name))
                    : [],
                _employees = axes.Contains(SalesSummaryAxis.Staff)
                    ? (await db.Employees.AsNoTracking().Select(e => new { e.Id, e.Code, e.Name }).ToListAsync(ct)).ToDictionary(e => e.Id, e => (e.Code, e.Name))
                    : [],
                _departments = axes.Contains(SalesSummaryAxis.Department)
                    ? (await db.Departments.AsNoTracking().Select(d => new { d.Id, d.Code, d.Name }).ToListAsync(ct)).ToDictionary(d => d.Id, d => (d.Code, d.Name))
                    : [],
                _products = axes.Contains(SalesSummaryAxis.Product)
                    ? (await db.Products.AsNoTracking().Select(p => new { p.Id, p.Code, p.Name }).ToListAsync(ct)).ToDictionary(p => p.Id, p => (p.Code, p.Name))
                    : [],
            };
        }

        /// <summary>得意先（請求先）の並び順と表示。</summary>
        /// <param name="id">得意先の Id。</param>
        /// <returns>並び順と表示。</returns>
        public (string Sort, string Label) Customer(int id) => Of(_customers, id, "得意先不明");

        /// <summary>担当者の並び順と表示。</summary>
        /// <param name="id">社員の Id。</param>
        /// <returns>並び順と表示。</returns>
        public (string Sort, string Label) Staff(int? id) => Of(_employees, id, "担当者なし");

        /// <summary>部署の並び順と表示。</summary>
        /// <param name="id">部署の Id。</param>
        /// <returns>並び順と表示。</returns>
        public (string Sort, string Label) Department(int? id) => Of(_departments, id, "部署なし");

        /// <summary>商品の並び順と表示。</summary>
        /// <param name="id">商品の Id。</param>
        /// <returns>並び順と表示。</returns>
        public (string Sort, string Label) Product(int? id) => Of(_products, id, "商品なし");

        /// <summary>コードと名称から、並び順と表示を作る。ないものは最後に並べる。</summary>
        /// <param name="source">名称の一覧。</param>
        /// <param name="id">Id。</param>
        /// <param name="none">ないときの表示。</param>
        /// <returns>並び順と表示。</returns>
        private static (string Sort, string Label) Of(Dictionary<int, (string Code, string Name)> source, int? id, string none)
            => id is { } key && source.TryGetValue(key, out var value)
                ? (value.Code, $"{value.Code} {value.Name}")
                : (LastKey, none);
    }
}
