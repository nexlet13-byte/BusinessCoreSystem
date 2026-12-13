using System.ComponentModel.DataAnnotations;

namespace BusinessCore.Application.Common;

/// <summary>小数点以下の桁数の上限。DB で黙って丸められないように、入力の段階で止める。</summary>
/// <param name="places">小数点以下の桁数の上限。</param>
[AttributeUsage(AttributeTargets.Property)]
public sealed class MaxDecimalPlacesAttribute(int places) : ValidationAttribute("{0}は小数第{1}位までで入力してください。")
{
    /// <summary>小数点以下の桁数の上限。</summary>
    public int Places { get; } = places;

    /// <summary>値の小数の桁数が上限以内かを確かめる。</summary>
    /// <param name="value">入力値。</param>
    /// <returns>上限以内（または未入力）なら true。</returns>
    public override bool IsValid(object? value)
        => value is null || (value is decimal d && decimal.Round(d, Places) == d);

    /// <summary>エラーメッセージを作る。</summary>
    /// <param name="name">項目の表示名。</param>
    /// <returns>エラーメッセージ。</returns>
    public override string FormatErrorMessage(string name)
        => string.Format(System.Globalization.CultureInfo.CurrentCulture, ErrorMessageString, name, Places);
}
