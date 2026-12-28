package jp.businesscore.attendance.summary;

import java.time.YearMonth;
import java.util.List;

/**
 * 1人の1か月の集計（画面に出す形）。
 *
 * @param employeeId 社員の主キー
 * @param employeeNo 社員番号
 * @param name       社員の名前
 * @param month      月
 * @param days       日ごとの行（月の1日から末日まで）
 * @param totals     月の合計
 * @param limit      36協定の判定
 * @param active     いま有効な社員か（無効な社員は、記録がある月の一覧にだけ出る）
 * @param unbackedRequests 承認済みの時間外・休日労働の申請のうち、打刻で覆われない分がある件数（月の締めの警告）
 */
public record EmployeeSummary(Long employeeId, String employeeNo, String name, YearMonth month, List<DayRow> days,
                              MonthTotals totals, LimitResult limit, boolean active,
                              int unbackedRequests) {
}
