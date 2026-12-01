using System.ComponentModel.DataAnnotations;

namespace BusinessCore.Application.Common;

/// <summary>小数点以下の桁数の上限。DB で黙って丸められないように、入力の段階で止める。</summary>
[AttributeUsage(AttributeTargets.Property)]
public sealed class MaxDecimalPlacesAttribute(int places) : ValidationAttribute("{0}は小数第{1}位までで入力してください。")
{
    public int Places { get; } = places;

    public override bool IsValid(object? value)
        => value is null || (value is decimal d && decimal.Round(d, Places) == d);

    public override string FormatErrorMessage(string name)
        => string.Format(System.Globalization.CultureInfo.CurrentCulture, ErrorMessageString, name, Places);
}
