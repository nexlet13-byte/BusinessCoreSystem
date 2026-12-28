package jp.businesscore.attendance.payroll;

import java.math.BigDecimal;
import java.math.RoundingMode;
import jp.businesscore.attendance.common.BusinessRuleException;

/**
 * 給与の計算（設定と確定値だけから決まる、状態を持たない計算）。
 *
 * <p>割増賃金は、各区分の月の合計の分から計算し、項目ごとに1円未満を四捨五入する。社会保険料の本人負担分は、
 * 給与から控除する場合の端数処理（50銭以下切り捨て、50銭を超えたら切り上げ）で丸める。社会保険料の対象額は、
 * 簡略に総支給額とする（標準報酬月額の表は使わない）。源泉所得税は、サンプルの区間表で引く。
 */
public final class PayrollCalculator {

    /** 法定内残業の率（割増なし）。 */
    static final BigDecimal LEGAL_OVERTIME = new BigDecimal("1.00");

    /** 時間外（月60時間以内）の率。 */
    static final BigDecimal OVERTIME = new BigDecimal("1.25");

    /** 時間外（月60時間超）の率。 */
    static final BigDecimal OVER60 = new BigDecimal("1.50");

    /** 休日労働（法定休日）の率。 */
    static final BigDecimal HOLIDAY = new BigDecimal("1.35");

    /** 深夜の加算率（深夜の分すべてに加える。時間外＋深夜は1.50、60時間超＋深夜は1.75、休日労働＋深夜は1.60になる）。 */
    static final BigDecimal NIGHT = new BigDecimal("0.25");

    /** 1時間の分。 */
    private static final BigDecimal MINUTES_PER_HOUR = BigDecimal.valueOf(60);

    /** 使わせない。 */
    private PayrollCalculator() {
    }

    /**
     * 1人の1か月分の給与を計算する。
     *
     * @param in    入力
     * @param rules 会社の規則
     * @return 結果
     * @throws BusinessRuleException 差引支給額がマイナスになるとき
     */
    public static PayrollResult calculate(PayrollInput in, PayrollRules rules) {
        try {
            return compute(in, rules);
        } catch (ArithmeticException e) {
            throw new BusinessRuleException("金額が大きすぎて計算できません。基本給・手当・月平均所定労働時間を確かめてください。");
        }
    }

    /**
     * 計算の本体（桁あふれは {@link ArithmeticException}）。
     *
     * @param in    入力
     * @param rules 会社の規則
     * @return 結果
     */
    private static PayrollResult compute(PayrollInput in, PayrollRules rules) {
        BigDecimal basis = BigDecimal.valueOf((long) in.baseSalary() + in.fixedAllowance());
        // 割増の基礎の1分あたりの金額の分母（月平均所定労働時間 × 60 分）
        BigDecimal minuteDivisor = rules.avgMonthlyHours().multiply(MINUTES_PER_HOUR);
        BigDecimal hourly = basis.divide(rules.avgMonthlyHours(), 2, RoundingMode.HALF_UP);
        int legalOvertimePay = byMinutes(basis, in.legalOvertimeMin(), LEGAL_OVERTIME, minuteDivisor);
        int overtimePay = byMinutes(basis, in.overtimeMin(), OVERTIME, minuteDivisor);
        int over60Pay = byMinutes(basis, in.over60Min(), OVER60, minuteDivisor);
        int holidayPay = byMinutes(basis, in.holidayMin(), HOLIDAY, minuteDivisor);
        int nightPay = byMinutes(basis, in.nightMin(), NIGHT, minuteDivisor);
        int absence = in.scheduledDays() == 0 ? 0 : yen(basis.multiply(in.absenceDays()
                .add(in.unpaidCompensatoryDays())).divide(BigDecimal.valueOf(in.scheduledDays()), 10,
                RoundingMode.HALF_UP));
        int lateEarly = byMinutes(basis, in.lateEarlyMin(), BigDecimal.ONE, minuteDivisor);
        // 週40時間超で時間外に移った所定内の分は、月給に含まれているので、×1.00 の分を差し引く（割増の分だけを払う）
        int shiftedOffset = byMinutes(basis, in.shiftedScheduledMin(), BigDecimal.ONE, minuteDivisor);
        long grossRaw = (long) in.baseSalary() + in.fixedAllowance() + in.commuteAllowance() + legalOvertimePay
                + overtimePay + over60Pay + holidayPay + nightPay - absence - lateEarly - shiftedOffset;
        int gross = Math.toIntExact(Math.max(0, grossRaw));
        int health = deduct(gross, rules.healthEmployee());
        int pension = deduct(gross, rules.pensionEmployee());
        int employment = deduct(gross, rules.employmentEmployee());
        int nontaxableCommute = Math.min(in.commuteAllowance(), rules.commuteNontaxableLimit());
        int taxable = Math.max(0, gross - nontaxableCommute - health - pension - employment);
        int tax = withholding(taxable, rules);
        int net = gross - health - pension - employment - tax - in.residentTax();
        if (net < 0) {
            throw new BusinessRuleException("差引支給額がマイナスになります（総支給額 " + gross + "円、控除の合計 "
                    + (gross - net) + "円）。");
        }
        return new PayrollResult(hourly, legalOvertimePay, overtimePay, over60Pay, holidayPay, nightPay, absence,
                lateEarly, gross, health, pension, employment, taxable, tax, in.residentTax(), net,
                deduct(gross, rules.healthEmployer()), deduct(gross, rules.pensionEmployer()),
                deduct(gross, rules.employmentEmployer()), yen(BigDecimal.valueOf(gross).multiply(rules.workersComp())),
                shiftedOffset);
    }

    /**
     * 分に応じた金額（基礎 × 分 × 率 ÷ （月平均所定労働時間 × 60））を、1円未満を四捨五入して返す。
     *
     * @param basis        割増賃金の基礎（基本給＋固定手当）
     * @param minutes      分
     * @param multiplier   率
     * @param minuteDivisor 月平均所定労働時間 × 60
     * @return 円
     */
    private static int byMinutes(BigDecimal basis, int minutes, BigDecimal multiplier, BigDecimal minuteDivisor) {
        return yen(basis.multiply(BigDecimal.valueOf(minutes)).multiply(multiplier).divide(minuteDivisor, 10,
                RoundingMode.HALF_UP));
    }

    /**
     * 1円未満を四捨五入する。
     *
     * @param amount 金額
     * @return 円
     */
    private static int yen(BigDecimal amount) {
        return amount.setScale(0, RoundingMode.HALF_UP).intValueExact();
    }

    /**
     * 社会保険料の本人負担分（給与から控除する額）。端数が50銭以下なら切り捨て、50銭を超えたら切り上げる。
     *
     * @param base 対象額（円）
     * @param rate 率
     * @return 円
     */
    private static int deduct(int base, BigDecimal rate) {
        return BigDecimal.valueOf(base).multiply(rate).setScale(0, RoundingMode.HALF_DOWN).intValueExact();
    }

    /**
     * 課税対象額に当たる区間の税額を返す（課税対象額以下で最も大きい下限の区間）。
     *
     * @param taxable 課税対象額
     * @param rules   規則（区間は下限の昇順）
     * @return 税額（円）
     */
    private static int withholding(int taxable, PayrollRules rules) {
        int tax = 0;
        for (PayrollRules.Bracket b : rules.brackets()) {
            if (taxable >= b.lowerBound()) {
                tax = b.tax();
            }
        }
        return tax;
    }
}
