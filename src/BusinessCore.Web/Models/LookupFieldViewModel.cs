using BusinessCore.Application.Lookup;

namespace BusinessCore.Web.Models;

/// <summary>コード入力＋虫眼鏡の欄。Id を持つ hidden は呼び出し側の画面に置く。</summary>
/// <param name="Label">項目名（得意先、商品）。</param>
/// <param name="Selected">選択済みのマスタ。</param>
/// <param name="Small">明細行などの小さい表示。</param>
public sealed record LookupFieldViewModel(string Label, LookupItem? Selected, bool Small = false);
