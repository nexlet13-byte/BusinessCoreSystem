using BusinessCore.Application.Abstractions;
using BusinessCore.Application.Lookup;
using BusinessCore.Domain.Common;
using BusinessCore.Domain.Masters;
using Microsoft.EntityFrameworkCore;

namespace BusinessCore.Application.Reports;

/// <summary>
/// 得意先（請求先）ごとの一覧表に共通の、対象の絞り込み（営業担当者と得意先コードの範囲）と、担当者ごとのまとめ方。
/// <para>
/// 担当者の絞り込みには2つの方式がある。この型の <see cref="LoadAsync"/> は、得意先マスタの今の営業担当者で絞る（残高一覧・年齢表・請求一覧・元帳・入金残一覧・入金明細一覧・入金集計）。
/// 売上集計のように、売上伝票に付いている担当者で絞る帳票は、担当者を渡さずにコードの範囲だけを読み込み、
/// 担当者は <see cref="FindStaffAsync"/> で探して、自分で絞る。
/// </para>
/// </summary>
internal sealed class ReportTargets
{
    /// <summary>担当者がない請求先の見出し。</summary>
    private const string NoStaff = "担当者なし";

    /// <summary>絞り込む担当者。指定なしは null。</summary>
    private readonly Employee? _staff;

    /// <summary>得意先（請求先）コードの開始。指定なしは null。</summary>
    private readonly string? _from;

    /// <summary>得意先（請求先）コードの終了。指定なしは null。</summary>
    private readonly string? _to;

    /// <summary>条件の表示で使う、コードの呼び方。</summary>
    private readonly string _codeName;

    /// <summary>社員の一覧（担当者の表示用）。</summary>
    private readonly Dictionary<int, Employee> _employees;

    /// <summary>担当者かコードの範囲の指定があるか。指定がなければ絞り込まない。</summary>
    private readonly bool _isFiltered;

    /// <summary>条件を作る。</summary>
    /// <param name="staff">絞り込む担当者。</param>
    /// <param name="from">得意先（請求先）コードの開始。</param>
    /// <param name="to">得意先（請求先）コードの終了。</param>
    /// <param name="employees">社員の一覧。</param>
    /// <param name="codeName">コードの呼び方。</param>
    /// <param name="isFiltered">担当者かコードの範囲の指定があるか。</param>
    private ReportTargets(
        Employee? staff, string? from, string? to, Dictionary<int, Employee> employees, string codeName, bool isFiltered)
        => (_staff, _from, _to, _employees, _codeName, _isFiltered) = (staff, from, to, employees, codeName, isFiltered);

    /// <summary>指定した条件（帳票の見出しに出す）。指定がなければ空。</summary>
    public string Description => string.Join("　", new[]
    {
        _staff is null ? null : $"担当者：{_staff.Code} {_staff.Name}",
        _from is null && _to is null ? null : $"{_codeName}コード：{_from}〜{_to}",
    }.OfType<string>());

    /// <summary>入力された条件を読み込む。</summary>
    /// <param name="db">データベース。</param>
    /// <param name="staffCode">営業担当者の社員コード。</param>
    /// <param name="customerCodeFrom">得意先（請求先）コードの開始。</param>
    /// <param name="customerCodeTo">得意先（請求先）コードの終了。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <param name="codeName">コードの呼び方（請求先、得意先）。</param>
    /// <returns>条件。</returns>
    public static async Task<ReportTargets> LoadAsync(
        IAppDbContext db, string? staffCode, string? customerCodeFrom, string? customerCodeTo, CancellationToken ct,
        string codeName = "請求先")
    {
        var from = Normalize(customerCodeFrom);
        var to = Normalize(customerCodeTo);
        var employees = await db.Employees.AsNoTracking().ToDictionaryAsync(e => e.Id, ct);
        var staffKey = Normalize(staffCode);
        var staff = staffKey is null
            ? null
            : employees.Values.FirstOrDefault(e => e.Code == staffKey) ?? throw StaffNotFound(staffKey);

        // コードの範囲は、一覧や請求締めと同じく、データベースの並び順で判定する（ハイフンを含むコードは、文字コード順と違う）。
        var isFiltered = staff is not null || from is not null || to is not null;
        if (from is not null && to is not null
            && !await db.Customers.AnyAsync(c => string.Compare(c.Code, from) >= 0 && string.Compare(c.Code, to) <= 0, ct)
            && await db.Customers.AnyAsync(c => string.Compare(c.Code, to) >= 0 && string.Compare(c.Code, from) <= 0, ct))
        {
            // 開始と終了を入れ替えると得意先があるなら、指定の順が逆。
            throw new DomainException($"{codeName}コードは、開始が終了より後にならないように指定してください。");
        }

        return new ReportTargets(staff, from, to, employees, codeName, isFiltered);
    }

    /// <summary>社員コードから社員を探す。コードは全角や小文字でも一致する。指定がなければ null。</summary>
    /// <param name="db">データベース。</param>
    /// <param name="staffCode">社員コード。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>社員。指定がなければ null。</returns>
    /// <exception cref="DomainException">社員がいないとき。</exception>
    public static async Task<Employee?> FindStaffAsync(IAppDbContext db, string? staffCode, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(db);
        var code = Normalize(staffCode);
        return code is null
            ? null
            : await db.Employees.AsNoTracking().FirstOrDefaultAsync(e => e.Code == code, ct) ?? throw StaffNotFound(code);
    }

    /// <summary>商品コードから商品を探す。コードは全角や小文字でも一致する。指定がなければ null。</summary>
    /// <param name="db">データベース。</param>
    /// <param name="productCode">商品コード。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>商品。指定がなければ null。</returns>
    /// <exception cref="DomainException">商品がないとき。</exception>
    public static async Task<Product?> FindProductAsync(IAppDbContext db, string? productCode, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(db);
        var code = MasterLookupService.NormalizeCode(productCode);
        return code.Length == 0
            ? null
            : await db.Products.AsNoTracking().FirstOrDefaultAsync(p => p.Code == code, ct)
                ?? throw new DomainException($"商品コード「{code}」の商品がありません。");
    }

    /// <summary>
    /// 得意先の問い合わせを、条件（担当者と得意先コードの範囲）で絞り込む。Id の一覧を作って IN 句で渡さずに、
    /// 問い合わせの中の EXISTS や結合に使えるよう、条件のまま返す。担当者は今の得意先マスタの値で絞る。
    /// </summary>
    /// <param name="customers">得意先の問い合わせ。</param>
    /// <returns>絞り込んだ問い合わせ。</returns>
    public IQueryable<Customer> Filter(IQueryable<Customer> customers)
    {
        ArgumentNullException.ThrowIfNull(customers);
        var from = _from;
        var to = _to;
        var query = customers;
        if (from is not null)
        {
            query = query.Where(c => string.Compare(c.Code, from) >= 0);
        }

        if (to is not null)
        {
            query = query.Where(c => string.Compare(c.Code, to) <= 0);
        }

        if (_staff is { } staff)
        {
            var staffId = staff.Id;
            query = query.Where(c => c.StaffEmployeeId == staffId);
        }

        return query;
    }

    /// <summary>
    /// 一覧に出す列（Id・コード・名称・担当者）だけを読む得意先の問い合わせにする。得意先マスタの全列を読まないために使う。
    /// </summary>
    /// <param name="customers">得意先の問い合わせ。</param>
    /// <returns>列を絞った得意先の問い合わせ。追跡しない。</returns>
    public static IQueryable<Customer> Slim(IQueryable<Customer> customers)
    {
        ArgumentNullException.ThrowIfNull(customers);
        return customers.AsNoTracking().Select(c => new Customer { Id = c.Id, Code = c.Code, Name = c.Name, StaffEmployeeId = c.StaffEmployeeId });
    }

    /// <summary>
    /// 絞り込みの問い合わせ。条件の指定がなければ null（絞り込まない）。伝票や入金の問い合わせに
    /// <c>scope.Any(c =&gt; c.Id == x.CustomerId)</c> と書いて、Id の一覧（IN 句）でなく EXISTS で絞り込むのに使う。
    /// 条件を問い合わせの中の EXISTS にするため、<c>IQueryable</c> のまま（<c>AsEnumerable</c> や <c>ToList</c> を挟まずに）、同じ DbContext の得意先を渡す。
    /// </summary>
    /// <param name="customers">得意先の問い合わせ。</param>
    /// <returns>絞り込んだ問い合わせ。指定がなければ null。</returns>
    public IQueryable<Customer>? Scope(IQueryable<Customer> customers)
        => _isFiltered ? Filter(customers) : null;

    /// <summary>社員の Id から社員を返す。</summary>
    /// <param name="id">社員の Id。</param>
    /// <returns>社員。担当者なしは null。</returns>
    public Employee? StaffById(int? id) => id is { } key ? _employees.GetValueOrDefault(key) : null;

    /// <summary>請求先の営業担当者を返す。</summary>
    /// <param name="customer">請求先。</param>
    /// <returns>担当者。担当者なしは null。</returns>
    public Employee? StaffOf(Customer customer)
        => customer.StaffEmployeeId is { } id ? _employees.GetValueOrDefault(id) : null;

    /// <summary>行を担当者ごとに分ける。担当者は社員コードの順に並べ、担当者なしを最後にする。</summary>
    /// <typeparam name="TRow">行の型。</typeparam>
    /// <param name="rows">行。</param>
    /// <param name="staff">行の担当者の社員コードと氏名。</param>
    /// <param name="subtotals">担当者ごとに分けるか。分けない場合は、見出しのない1つにまとめる。</param>
    /// <returns>見出しと行の一覧。</returns>
    public static IReadOnlyList<(string? Label, IReadOnlyList<TRow> Rows)> Group<TRow>(
        IReadOnlyList<TRow> rows, Func<TRow, (string? Code, string? Name)> staff, bool subtotals)
        => subtotals
            ? rows.GroupBy(staff)
                .OrderBy(g => g.Key.Code is null)
                .ThenBy(g => g.Key.Code, StringComparer.Ordinal)
                .Select(g => ((string?)(g.Key.Code is null ? NoStaff : $"{g.Key.Code} {g.Key.Name}"), (IReadOnlyList<TRow>)g.ToList()))
                .ToList()
            : [(null, rows)];

    /// <summary>社員が見つからないときの例外。</summary>
    /// <param name="code">正規化した社員コード。</param>
    /// <returns>例外。</returns>
    private static DomainException StaffNotFound(string code)
        => new($"社員コード「{code}」の社員がありません。");

    /// <summary>コードを、全角英数字や小文字でも一致するようにそろえる（マスタの検索と同じ）。空なら null。</summary>
    /// <param name="code">入力されたコード。</param>
    /// <returns>そろえたコード。</returns>
    private static string? Normalize(string? code)
        => string.IsNullOrWhiteSpace(code) ? null : MasterLookupService.NormalizeCode(code);
}
