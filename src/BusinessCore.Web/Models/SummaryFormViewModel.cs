using BusinessCore.Application.Reports;

namespace BusinessCore.Web.Models;

/// <summary>集計の軸の選択肢1つ（1段目・2段目の選択欄の、option 1つ分）。</summary>
/// <param name="Value">option の値（軸の列挙型の名前）。</param>
/// <param name="Name">画面に出す軸の名前。</param>
/// <param name="IsFirst">1段目で選ばれているか。</param>
/// <param name="IsSecond">2段目で選ばれているか。</param>
public sealed record SummaryAxisOption(string Value, string Name, bool IsFirst, bool IsSecond);

/// <summary>集計の条件フォーム（売上集計・入金集計の画面で共通の表示）に渡す内容。</summary>
/// <param name="DateLabel">期間の日付の呼び名（「売上日」「入金日」）。</param>
/// <param name="From">期間の開始（yyyy-MM-dd）。</param>
/// <param name="To">期間の終了（yyyy-MM-dd）。</param>
/// <param name="Axes">軸の選択肢。</param>
/// <param name="Compare">前年同期と比べるか。</param>
/// <param name="Targets">担当者・請求先コードの条件欄。</param>
public sealed record SummaryFormViewModel(
    string DateLabel, string? From, string? To, IReadOnlyList<SummaryAxisOption> Axes, bool Compare, ReportTargetFields Targets);
