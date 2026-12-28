package jp.businesscore.attendance.payroll;

import java.math.BigDecimal;

/**
 * 1人の1か月分の給与計算の結果（円）。
 *
 * @param hourlyRate           時間単価（基本給＋固定手当を月平均所定労働時間で割った値。丸めない値を小数第2位に表示用に丸めたもの）
 * @param legalOvertimePay     法定内残業の手当（×1.00）
 * @param overtimePay          時間外の手当（60時間以内。×1.25）
 * @param over60Pay            時間外の手当（60時間超。×1.50）
 * @param holidayPay           休日労働の手当（×1.35）
 * @param nightPay             深夜の加算（深夜の分 ×0.25）
 * @param absenceDeduction     欠勤・無給の代休の控除
 * @param lateEarlyDeduction   遅刻・早退の控除
 * @param grossPay             総支給額
 * @param healthEmployee       健康保険（本人）
 * @param pensionEmployee      厚生年金（本人）
 * @param employmentEmployee   雇用保険（本人）
 * @param taxableAmount        源泉所得税の課税対象額
 * @param withholdingTax       源泉所得税
 * @param residentTax          住民税
 * @param netPay               差引支給額
 * @param healthEmployer       健康保険（会社）
 * @param pensionEmployer      厚生年金（会社）
 * @param employmentEmployer   雇用保険（会社）
 * @param workersCompEmployer  労災保険（会社）
 * @param shiftedOffset        週40時間超で時間外に移った所定内の分の差引（月給に含まれる分。×1.00）
 */
public record PayrollResult(BigDecimal hourlyRate, int legalOvertimePay, int overtimePay, int over60Pay,
                            int holidayPay, int nightPay, int absenceDeduction, int lateEarlyDeduction, int grossPay,
                            int healthEmployee, int pensionEmployee, int employmentEmployee, int taxableAmount,
                            int withholdingTax, int residentTax, int netPay, int healthEmployer, int pensionEmployer,
                            int employmentEmployer, int workersCompEmployer, int shiftedOffset) {

    /**
     * 本人の控除の合計（社会保険料・源泉所得税・住民税）を返す。
     *
     * @return 円
     */
    public int totalDeductions() {
        return healthEmployee + pensionEmployee + employmentEmployee + withholdingTax + residentTax;
    }

    /**
     * 割増賃金（時間外・休日労働・深夜）の合計を返す（法定内残業を含む）。
     *
     * @return 円
     */
    public int totalOvertimePay() {
        return legalOvertimePay + overtimePay + over60Pay + holidayPay + nightPay;
    }
}
