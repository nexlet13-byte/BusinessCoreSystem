using System.ComponentModel.DataAnnotations;
using System.Reflection;

namespace BusinessCore.Web.Infrastructure;

public static class EnumDisplayExtensions
{
    /// <summary>列挙値の [Display(Name=...)] を返す。</summary>
    public static string DisplayName(this Enum value)
    {
        ArgumentNullException.ThrowIfNull(value);
        return value.GetType().GetField(value.ToString())?.GetCustomAttribute<DisplayAttribute>()?.GetName() ?? value.ToString();
    }
}
