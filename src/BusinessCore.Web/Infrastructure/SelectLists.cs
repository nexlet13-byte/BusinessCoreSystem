using BusinessCore.Domain.Masters;
using Microsoft.AspNetCore.Mvc.Rendering;

namespace BusinessCore.Web.Infrastructure;

/// <summary>画面のドロップダウンの選択肢。</summary>
public static class SelectLists
{
    public static IEnumerable<SelectListItem> ClosingDays() => Days("締め");

    public static IEnumerable<SelectListItem> PaymentDays() => Days("払い");

    private static IEnumerable<SelectListItem> Days(string suffix)
        => Enumerable.Range(1, 28)
            .Select(d => new SelectListItem($"{d}日{suffix}", d.ToString()))
            .Append(new SelectListItem($"末日{suffix}", ClosingDay.EndOfMonthValue.ToString()));

    public static IEnumerable<SelectListItem> PaymentMonths()
        => [new("当月", "0"), new("翌月", "1"), new("翌々月", "2"), new("3か月後", "3")];

    public static IEnumerable<SelectListItem> Honorifics()
        => [new("御中", "御中"), new("様", "様")];
}
