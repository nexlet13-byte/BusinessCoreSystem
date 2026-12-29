package jp.businesscore.attendance.payroll;

import java.math.BigDecimal;
import java.util.List;

/**
 * 給与計算に使う会社の規則（設定の値）。率は 0〜1 の小数。
 *
 * @param avgMonthlyHours          月平均所定労働時間（時間単価の分母）
 * @param healthEmployee           健康保険の本人負担率
 * @param pensionEmployee          厚生年金の本人負担率
 * @param employmentEmployee       雇用保険の本人負担率
 * @param healthEmployer           健康保険の会社負担率
 * @param pensionEmployer          厚生年金の会社負担率
 * @param employmentEmployer       雇用保険の会社負担率
 * @param workersComp              労災保険の率（会社負担）
 * @param commuteNontaxableLimit   通勤手当の非課税の上限（月額・円）
 * @param brackets                 源泉所得税のサンプルの区間表（下限の昇順。先頭の下限は 0）
 */
public record PayrollRules(BigDecimal avgMonthlyHours, BigDecimal healthEmployee, BigDecimal pensionEmployee,
                           BigDecimal employmentEmployee, BigDecimal healthEmployer, BigDecimal pensionEmployer,
                           BigDecimal employmentEmployer, BigDecimal workersComp, int commuteNontaxableLimit,
                           List<Bracket> brackets) {

    /**
     * 源泉所得税の区間（課税対象額が下限以上で、次の区間の下限より小さいとき、税額を引く）。
     *
     * @param lowerBound 下限（円）
     * @param tax        税額（円）
     */
    public record Bracket(int lowerBound, int tax) {
    }
}
