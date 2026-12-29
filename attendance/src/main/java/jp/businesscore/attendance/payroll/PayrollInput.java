package jp.businesscore.attendance.payroll;

import java.math.BigDecimal;

/**
 * 1人の1か月分の給与計算の入力（社員ごとの設定と、締めた月の確定値から作った値）。
 *
 * @param baseSalary        基本給（月給・円）
 * @param fixedAllowance    固定手当（円。割増賃金の基礎に入れる）
 * @param commuteAllowance  通勤手当（円。割増賃金の基礎から除く）
 * @param residentTax       住民税（月額・円）
 * @param legalOvertimeMin  法定内残業（分）
 * @param overtimeMin       時間外のうち月60時間以内の分（分）
 * @param over60Min         時間外のうち月60時間を超えた分（分）
 * @param holidayMin        休日労働（法定休日）の分
 * @param nightMin          深夜（全体）の分
 * @param lateEarlyMin      遅刻と早退の合計（分）
 * @param scheduledDays     その月の所定労働日数
 * @param absenceDays       欠勤の日数（半日は 0.5）
 * @param unpaidCompensatoryDays 無給として控除する代休の日数（有給の設定なら 0）
 * @param shiftedScheduledMin 週40時間を超えた分として時間外に移った、所定内の分（月給に含まれるので、二重に払わない）
 */
public record PayrollInput(int baseSalary, int fixedAllowance, int commuteAllowance, int residentTax,
                           int legalOvertimeMin, int overtimeMin, int over60Min, int holidayMin, int nightMin,
                           int lateEarlyMin, int scheduledDays, BigDecimal absenceDays,
                           BigDecimal unpaidCompensatoryDays, int shiftedScheduledMin) {

    /**
     * 時間外に移った所定内の分がない入力を作る。
     *
     * @param baseSalary        基本給
     * @param fixedAllowance    固定手当
     * @param commuteAllowance  通勤手当
     * @param residentTax       住民税
     * @param legalOvertimeMin  法定内残業（分）
     * @param overtimeMin       時間外・60時間以内（分）
     * @param over60Min         時間外・60時間超（分）
     * @param holidayMin        休日労働（分）
     * @param nightMin          深夜（分）
     * @param lateEarlyMin      遅刻・早退（分）
     * @param scheduledDays     所定労働日数
     * @param absenceDays       欠勤の日数
     * @param unpaidCompensatoryDays 無給の代休の日数
     */
    public PayrollInput(int baseSalary, int fixedAllowance, int commuteAllowance, int residentTax,
                        int legalOvertimeMin, int overtimeMin, int over60Min, int holidayMin, int nightMin,
                        int lateEarlyMin, int scheduledDays, BigDecimal absenceDays,
                        BigDecimal unpaidCompensatoryDays) {
        this(baseSalary, fixedAllowance, commuteAllowance, residentTax, legalOvertimeMin, overtimeMin, over60Min,
                holidayMin, nightMin, lateEarlyMin, scheduledDays, absenceDays, unpaidCompensatoryDays, 0);
    }
}
