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
 */
public record EmployeeSummary(Long employeeId, String employeeNo, String name, YearMonth month, List<DayRow> days,
                              MonthTotals totals, LimitResult limit) {
}
