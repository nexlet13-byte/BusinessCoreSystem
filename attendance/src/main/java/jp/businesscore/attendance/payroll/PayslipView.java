package jp.businesscore.attendance.payroll;

import java.math.BigDecimal;
import java.text.DecimalFormat;
import java.time.YearMonth;
import java.util.ArrayList;
import java.util.List;
import jp.businesscore.attendance.summary.Minutes;

/**
 * 給与明細の表示用データ。画面と PDF で数字がずれないように、表示する文字列をここで1度だけ作る。
 * 会社負担（保険の会社分）は、社員に見せないので含めない。
 *
 * @param month           対象月
 * @param paymentDate     支給日（{@code yyyy年M月d日}）
 * @param employeeNo      社員番号（締めた時点のもの）
 * @param employeeName    氏名（締めた時点のもの）
 * @param attendance      勤怠の項目
 * @param earnings        支給の項目（控除として引く欠勤・遅刻早退・週40時間の調整もマイナスの行として含む）
 * @param gross           総支給額
 * @param deductions      控除の項目
 * @param totalDeductions 控除合計
 * @param net             差引支給額（振込額）
 * @param taxable         源泉所得税の課税対象額（参考）
 */
public record PayslipView(YearMonth month, String paymentDate, String employeeNo, String employeeName,
                          List<Line> attendance, List<Line> earnings, String gross, List<Line> deductions,
                          String totalDeductions, String net, String taxable) {

    /**
     * 明細の1行。
     *
     * @param label 項目名
     * @param value 値（整形済み）
     */
    public record Line(String label, String value) {
    }

    /**
     * 給与の1回の計算と社員の結果から、明細を作る。
     *
     * @param run               給与計算（確定したもの）
     * @param slip              社員の結果
     * @param compensatoryTaken その月に取った代休の日数（締めの確定値。有給でも無給でも取った日数）
     * @return 明細
     */
    public static PayslipView of(PayrollRun run, PayrollSlip slip, BigDecimal compensatoryTaken) {
        List<Line> work = new ArrayList<>();
        work.add(new Line("所定労働日数", slip.getScheduledDays() + " 日"));
        work.add(new Line("欠勤日数", days(slip.getAbsenceDays())));
        work.add(new Line("代休日数", days(compensatoryTaken)));
        work.add(new Line("法定内残業", Minutes.format(slip.getLegalOvertimeMin())));
        work.add(new Line("時間外（60時間以内）", Minutes.format(slip.getOvertimeMin())));
        work.add(new Line("時間外（60時間超）", Minutes.format(slip.getOver60Min())));
        work.add(new Line("休日労働", Minutes.format(slip.getHolidayMin())));
        work.add(new Line("深夜", Minutes.format(slip.getNightMin())));
        work.add(new Line("遅刻・早退", Minutes.format(slip.getLateEarlyMin())));

        List<Line> pay = new ArrayList<>();
        pay.add(new Line("基本給", yen(slip.getBaseSalary())));
        pay.add(new Line("固定手当", yen(slip.getFixedAllowance())));
        pay.add(new Line("通勤手当", yen(slip.getCommuteAllowance())));
        pay.add(new Line("法定内残業手当", yen(slip.getLegalOvertimePay())));
        pay.add(new Line("時間外手当", yen(slip.getOvertimePay())));
        pay.add(new Line("時間外手当（60時間超）", yen(slip.getOver60Pay())));
        pay.add(new Line("休日労働手当", yen(slip.getHolidayPay())));
        pay.add(new Line("深夜手当", yen(slip.getNightPay())));
        // 無給の代休の控除は、欠勤と同じ式で、欠勤控除の額に含まれている
        String absenceLabel = slip.getCompensatoryDays().signum() > 0 ? "欠勤・代休控除" : "欠勤控除";
        pay.add(new Line(absenceLabel, yen(-slip.getAbsenceDeduction())));
        pay.add(new Line("遅刻・早退控除", yen(-slip.getLateEarlyDeduction())));
        pay.add(new Line("週40時間の調整", yen(-slip.getShiftedOffset())));

        long total = (long) slip.getHealthEmployee() + slip.getPensionEmployee() + slip.getEmploymentEmployee()
                + slip.getWithholdingTax() + slip.getResidentTax();
        List<Line> ded = new ArrayList<>();
        ded.add(new Line("健康保険", yen(slip.getHealthEmployee())));
        ded.add(new Line("厚生年金", yen(slip.getPensionEmployee())));
        ded.add(new Line("雇用保険", yen(slip.getEmploymentEmployee())));
        ded.add(new Line("源泉所得税", yen(slip.getWithholdingTax())));
        ded.add(new Line("住民税", yen(slip.getResidentTax())));

        YearMonth ym = YearMonth.from(run.getMonth());
        String date = run.getPaymentDate() == null ? "-"
                : run.getPaymentDate().getYear() + "年" + run.getPaymentDate().getMonthValue() + "月"
                + run.getPaymentDate().getDayOfMonth() + "日";
        return new PayslipView(ym, date, slip.getEmployeeNo(), slip.getEmployeeName(), List.copyOf(work),
                List.copyOf(pay), yen(slip.getGrossPay()), List.copyOf(ded), yen(total), yen(slip.getNetPay()),
                yen(slip.getTaxableAmount()));
    }

    /**
     * 対象月の表示（例：2026年12月分）。
     *
     * @return 表示
     */
    public String monthLabel() {
        return month.getYear() + "年" + month.getMonthValue() + "月分";
    }

    /**
     * 金額を3桁区切りにする（負の数は「-」を付ける）。
     *
     * @param amount 円
     * @return 例「300,000」「-1,200」
     */
    static String yen(long amount) {
        return new DecimalFormat("#,##0").format(amount);
    }

    /**
     * 日数を整形する（半日は 0.5）。
     *
     * @param days 日数
     * @return 例「1 日」「0.5 日」
     */
    private static String days(BigDecimal days) {
        return days.stripTrailingZeros().toPlainString() + " 日";
    }
}
