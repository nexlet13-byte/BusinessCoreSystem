using BusinessCore.Application.Lookup;

namespace BusinessCore.Web.Models;

/// <summary>コード入力＋虫眼鏡の欄。Id を持つ hidden は呼び出し側の画面に置く。</summary>
/// <param name="Label">項目名（得意先、商品、受注番号）。</param>
/// <param name="Selected">選択済みのマスタ。</param>
/// <param name="Small">明細行などの小さい表示。</param>
/// <param name="InputName">入力欄の値を送信する場合の name（検索条件で使う）。</param>
/// <param name="Value">入力欄の初期値。省略時は選択済みマスタのコード。</param>
/// <param name="ShowName">名称欄を出すか。自由入力の欄では出さない。</param>
public sealed record LookupFieldViewModel(
    string Label, LookupItem? Selected, bool Small = false,
    string? InputName = null, string? Value = null, bool ShowName = true);
