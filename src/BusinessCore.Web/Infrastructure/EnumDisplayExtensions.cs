using System.ComponentModel.DataAnnotations;
using System.Reflection;

namespace BusinessCore.Web.Infrastructure;

/// <summary>列挙値を画面に表示するための拡張。</summary>
public static class EnumDisplayExtensions
{
    /// <summary>列挙値の [Display(Name=...)] を返す。</summary>
    /// <param name="value">列挙値。</param>
    /// <returns>表示名（指定がなければ列挙値の名前）。</returns>
    public static string DisplayName(this Enum value)
    {
        ArgumentNullException.ThrowIfNull(value);
        return value.GetType().GetField(value.ToString())?.GetCustomAttribute<DisplayAttribute>()?.GetName() ?? value.ToString();
    }
}
