using BusinessCore.Application.Reports;

namespace BusinessCore.Web.Models;

/// <summary>集計の結果（売上集計・入金集計の画面で共通の表示）に渡す内容。</summary>
/// <param name="Table">集計の表。</param>
/// <param name="Condition">PDF・CSV のリンクに付ける条件（画面の入力と同じ名前と値）。</param>
public sealed record SummaryResultViewModel(SummaryTable Table, IDictionary<string, string?> Condition);
