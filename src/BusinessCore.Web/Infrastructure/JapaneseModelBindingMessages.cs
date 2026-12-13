using Microsoft.AspNetCore.Mvc.ModelBinding.Metadata;

namespace BusinessCore.Web.Infrastructure;

/// <summary>入力値の変換に失敗したときの、フレームワーク標準メッセージを日本語にする。</summary>
public static class JapaneseModelBindingMessages
{
    /// <summary>入力値の変換に失敗した場合のメッセージを日本語にする。</summary>
    /// <param name="provider">メッセージの設定先。</param>
    public static void UseJapanese(this DefaultModelBindingMessageProvider provider)
    {
        ArgumentNullException.ThrowIfNull(provider);

        provider.SetValueMustNotBeNullAccessor(_ => "入力してください。");
        provider.SetValueMustBeANumberAccessor(name => $"{name}は数値で入力してください。");
        provider.SetAttemptedValueIsInvalidAccessor((value, name) => $"{name}の値「{value}」が正しくありません。");
        provider.SetValueIsInvalidAccessor(value => $"値「{value}」が正しくありません。");
        provider.SetMissingBindRequiredValueAccessor(name => $"{name}がありません。");
        provider.SetNonPropertyValueMustBeANumberAccessor(() => "数値で入力してください。");
        provider.SetNonPropertyAttemptedValueIsInvalidAccessor(value => $"値「{value}」が正しくありません。");
        provider.SetUnknownValueIsInvalidAccessor(name => $"{name}の値が正しくありません。");
        provider.SetNonPropertyUnknownValueIsInvalidAccessor(() => "値が正しくありません。");
        provider.SetMissingKeyOrValueAccessor(() => "入力してください。");
        provider.SetMissingRequestBodyRequiredValueAccessor(() => "送信内容がありません。");
    }
}
