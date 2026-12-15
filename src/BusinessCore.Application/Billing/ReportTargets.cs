using BusinessCore.Application.Abstractions;
using BusinessCore.Domain.Common;
using BusinessCore.Domain.Masters;
using Microsoft.EntityFrameworkCore;

namespace BusinessCore.Application.Billing;

/// <summary>
/// 請求先ごとの一覧表に共通の、対象の絞り込み（営業担当者と請求先コードの範囲）と、担当者ごとのまとめ方。
/// </summary>
internal sealed class ReportTargets
{
    /// <summary>担当者がない請求先の見出し。</summary>
    private const string NoStaff = "担当者なし";

    /// <summary>絞り込む担当者。指定なしは null。</summary>
    private readonly Employee? _staff;

    /// <summary>請求先コードの開始。指定なしは null。</summary>
    private readonly string? _from;

    /// <summary>請求先コードの終了。指定なしは null。</summary>
    private readonly string? _to;

    /// <summary>条件の表示で使う、コードの呼び方。</summary>
    private readonly string _codeName;

    /// <summary>社員の一覧（担当者の表示用）。</summary>
    private readonly Dictionary<int, Employee> _employees;

    /// <summary>条件を作る。</summary>
    /// <param name="staff">絞り込む担当者。</param>
    /// <param name="from">請求先コードの開始。</param>
    /// <param name="to">請求先コードの終了。</param>
    /// <param name="employees">社員の一覧。</param>
    /// <param name="codeName">コードの呼び方。</param>
    private ReportTargets(Employee? staff, string? from, string? to, Dictionary<int, Employee> employees, string codeName)
        => (_staff, _from, _to, _employees, _codeName) = (staff, from, to, employees, codeName);

    /// <summary>指定した条件（帳票の見出しに出す）。指定がなければ空。</summary>
    public string Description => string.Join("　", new[]
    {
        _staff is null ? null : $"担当者：{_staff.Code} {_staff.Name}",
        _from is null && _to is null ? null : $"{_codeName}コード：{_from}〜{_to}",
    }.OfType<string>());

    /// <summary>入力された条件を読み込む。</summary>
    /// <param name="db">データベース。</param>
    /// <param name="staffCode">営業担当者の社員コード。</param>
    /// <param name="customerCodeFrom">請求先コードの開始。</param>
    /// <param name="customerCodeTo">請求先コードの終了。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <param name="codeName">コードの呼び方（請求先、得意先）。</param>
    /// <returns>条件。</returns>
    public static async Task<ReportTargets> LoadAsync(
        IAppDbContext db, string? staffCode, string? customerCodeFrom, string? customerCodeTo, CancellationToken ct,
        string codeName = "請求先")
    {
        var code = Normalize(staffCode);
        var employees = await db.Employees.AsNoTracking().ToDictionaryAsync(e => e.Id, ct);
        var staff = code is null
            ? null
            : employees.Values.FirstOrDefault(e => e.Code == code)
                ?? throw new DomainException($"社員コード「{code}」の社員がありません。");
        return new ReportTargets(staff, Normalize(customerCodeFrom), Normalize(customerCodeTo), employees, codeName);
    }

    /// <summary>請求先が条件に合うか。担当者は今の得意先マスタの値で判定する。</summary>
    /// <param name="customer">請求先。</param>
    /// <returns>合えば true。</returns>
    public bool Matches(Customer customer)
        => (_from is null || string.CompareOrdinal(customer.Code, _from) >= 0)
            && (_to is null || string.CompareOrdinal(customer.Code, _to) <= 0)
            && (_staff is null || customer.StaffEmployeeId == _staff.Id);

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

    /// <summary>コードの前後の空白を除き、大文字にする。空なら null。</summary>
    /// <param name="code">入力されたコード。</param>
    /// <returns>そろえたコード。</returns>
    private static string? Normalize(string? code)
        => string.IsNullOrWhiteSpace(code) ? null : code.Trim().ToUpperInvariant();
}
