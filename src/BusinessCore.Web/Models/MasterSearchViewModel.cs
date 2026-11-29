namespace BusinessCore.Web.Models;

/// <summary>マスタ一覧の検索欄（キーワード＋虫眼鏡）。</summary>
/// <param name="LookupName">虫眼鏡の検索の種類。</param>
/// <param name="Label">マスタの名前。</param>
/// <param name="Keyword">入力中のキーワード。</param>
/// <param name="IncludeInactive">無効も表示するか。</param>
public sealed record MasterSearchViewModel(string LookupName, string Label, string? Keyword, bool IncludeInactive);
