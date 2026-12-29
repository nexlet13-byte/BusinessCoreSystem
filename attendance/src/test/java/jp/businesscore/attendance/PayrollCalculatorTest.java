package jp.businesscore.attendance;

import static org.assertj.core.api.Assertions.assertThat;
import static org.assertj.core.api.Assertions.assertThatThrownBy;

import java.math.BigDecimal;
import java.util.List;
import jp.businesscore.attendance.common.BusinessRuleException;
import jp.businesscore.attendance.payroll.PayrollCalculator;
import jp.businesscore.attendance.payroll.PayrollInput;
import jp.businesscore.attendance.payroll.PayrollResult;
import jp.businesscore.attendance.payroll.PayrollRules;
import org.junit.jupiter.api.Test;

/** 給与の計算（割増・控除・社会保険の端数・源泉所得税の区間・会社負担）を、データベースなしで確かめる。 */
class PayrollCalculatorTest {

    /** サンプルの区間表。 */
    private static final List<PayrollRules.Bracket> BRACKETS = List.of(new PayrollRules.Bracket(0, 0),
            new PayrollRules.Bracket(88000, 130), new PayrollRules.Bracket(110000, 1400));

    /**
     * 規則を作る（標準：月160時間、本人 健保5%・厚年9.15%・雇用0.5%、会社 健保5%・厚年9.15%・雇用0.85%・労災0.3%、通勤非課税15万円）。
     *
     * @return 規則
     */
    private static PayrollRules rules() {
        return new PayrollRules(new BigDecimal("160"), new BigDecimal("0.05"), new BigDecimal("0.0915"),
                new BigDecimal("0.005"), new BigDecimal("0.05"), new BigDecimal("0.0915"), new BigDecimal("0.0085"),
                new BigDecimal("0.003"), 150000, BRACKETS);
    }

    /**
     * 社会保険の率を0にした規則を作る（源泉所得税の区間を、総支給額から直接確かめるため）。
     *
     * @return 規則
     */
    private static PayrollRules noSocial() {
        return new PayrollRules(new BigDecimal("160"), BigDecimal.ZERO, BigDecimal.ZERO, BigDecimal.ZERO,
                BigDecimal.ZERO, BigDecimal.ZERO, BigDecimal.ZERO, BigDecimal.ZERO, 150000, BRACKETS);
    }

    /**
     * 基本給と手当だけの入力を作る（時間・日数はすべて 0）。
     *
     * @param base    基本給
     * @param fixed   固定手当
     * @param commute 通勤手当
     * @return 入力
     */
    private static PayrollInput pay(int base, int fixed, int commute) {
        return new PayrollInput(base, fixed, commute, 0, 0, 0, 0, 0, 0, 0, 20, BigDecimal.ZERO, BigDecimal.ZERO);
    }

    /**
     * 時間を指定した入力を作る（基本給30万円・固定手当2万円。時間単価2000円）。
     *
     * @param legal   法定内残業（分）
     * @param ot      時間外・60時間以内（分）
     * @param over60  60時間超（分）
     * @param holiday 休日労働（分）
     * @param night   深夜（分）
     * @return 入力
     */
    private static PayrollInput minutes(int legal, int ot, int over60, int holiday, int night) {
        return new PayrollInput(300000, 20000, 0, 0, legal, ot, over60, holiday, night, 0, 20, BigDecimal.ZERO,
                BigDecimal.ZERO);
    }

    /** 各区分の率：法定内残業×1.00、時間外×1.25、60時間超×1.50、休日労働×1.35、深夜は分すべてに×0.25を加える。 */
    @Test
    void premiumRatesPerCategory() {
        assertThat(PayrollCalculator.calculate(minutes(30, 0, 0, 0, 0), rules()).legalOvertimePay()).isEqualTo(1000);
        assertThat(PayrollCalculator.calculate(minutes(0, 60, 0, 0, 0), rules()).overtimePay()).isEqualTo(2500);
        assertThat(PayrollCalculator.calculate(minutes(0, 0, 120, 0, 0), rules()).over60Pay()).isEqualTo(6000);
        assertThat(PayrollCalculator.calculate(minutes(0, 0, 0, 60, 0), rules()).holidayPay()).isEqualTo(2700);
        assertThat(PayrollCalculator.calculate(minutes(0, 0, 0, 0, 120), rules()).nightPay()).isEqualTo(1000);
        PayrollResult all = PayrollCalculator.calculate(minutes(30, 60, 120, 60, 120), rules());
        assertThat(all.totalOvertimePay()).isEqualTo(1000 + 2500 + 6000 + 2700 + 1000);
        assertThat(all.hourlyRate()).isEqualByComparingTo("2000.00");
    }

    /** 深夜と重なる分は、時間外1.50・60時間超1.75・休日労働1.60になる（区分の率に深夜の0.25を足す）。 */
    @Test
    void nightOverlapsAddQuarter() {
        PayrollResult ot = PayrollCalculator.calculate(minutes(0, 60, 0, 0, 60), rules());
        assertThat(ot.overtimePay() + ot.nightPay()).isEqualTo(3000);
        PayrollResult o60 = PayrollCalculator.calculate(minutes(0, 0, 60, 0, 60), rules());
        assertThat(o60.over60Pay() + o60.nightPay()).isEqualTo(3500);
        PayrollResult hd = PayrollCalculator.calculate(minutes(0, 0, 0, 60, 60), rules());
        assertThat(hd.holidayPay() + hd.nightPay()).isEqualTo(3200);
    }

    /** 1円未満は四捨五入（2.5円は3円。2.4円は2円）。 */
    @Test
    void roundsHalfUpToYen() {
        PayrollRules r = rules();
        PayrollInput half = new PayrollInput(9600, 0, 0, 0, 0, 2, 0, 0, 0, 0, 20, BigDecimal.ZERO, BigDecimal.ZERO);
        assertThat(PayrollCalculator.calculate(half, r).overtimePay()).isEqualTo(3);
        PayrollInput below = new PayrollInput(9600, 0, 0, 0, 0, 0, 0, 0, 1, 0, 20, BigDecimal.ZERO, BigDecimal.ZERO);
        assertThat(PayrollCalculator.calculate(below, r).nightPay()).isEqualTo(0);
    }

    /** 欠勤の控除は、（基本給＋固定手当）÷所定労働日数×日数。半日は0.5日。無給の代休も同じ式。遅刻早退は時間単価×分÷60。 */
    @Test
    void deductsAbsenceCompensatoryAndLate() {
        PayrollInput one = new PayrollInput(300000, 20000, 0, 0, 0, 0, 0, 0, 0, 0, 20, BigDecimal.ONE,
                BigDecimal.ZERO);
        assertThat(PayrollCalculator.calculate(one, rules()).absenceDeduction()).isEqualTo(16000);
        PayrollInput half = new PayrollInput(300000, 20000, 0, 0, 0, 0, 0, 0, 0, 0, 20, new BigDecimal("0.5"),
                BigDecimal.ZERO);
        assertThat(PayrollCalculator.calculate(half, rules()).absenceDeduction()).isEqualTo(8000);
        PayrollInput comp = new PayrollInput(300000, 20000, 0, 0, 0, 0, 0, 0, 0, 0, 20, BigDecimal.ONE,
                BigDecimal.ONE);
        assertThat(PayrollCalculator.calculate(comp, rules()).absenceDeduction()).isEqualTo(32000);
        PayrollInput late = new PayrollInput(300000, 20000, 0, 0, 0, 0, 0, 0, 0, 90, 20, BigDecimal.ZERO,
                BigDecimal.ZERO);
        PayrollResult r = PayrollCalculator.calculate(late, rules());
        assertThat(r.lateEarlyDeduction()).isEqualTo(3000);
        assertThat(r.grossPay()).isEqualTo(317000);
    }

    /** 所定労働日数が0なら、欠勤の控除は0（0で割らない）。総支給額は0未満にならない。 */
    @Test
    void grossNeverNegative() {
        PayrollInput zeroDays = new PayrollInput(300000, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, BigDecimal.ONE,
                BigDecimal.ZERO);
        assertThat(PayrollCalculator.calculate(zeroDays, rules()).absenceDeduction()).isZero();
        PayrollInput big = new PayrollInput(1000, 0, 0, 0, 0, 0, 0, 0, 0, 0, 1, new BigDecimal("5"),
                BigDecimal.ZERO);
        assertThat(PayrollCalculator.calculate(big, rules()).grossPay()).isZero();
    }

    /** 社会保険の本人負担分：端数が50銭以下は切り捨て、50銭を超えたら切り上げ。 */
    @Test
    void socialInsuranceUsesHalfDown() {
        PayrollRules r = rules();
        assertThat(PayrollCalculator.calculate(pay(10, 0, 0), r).healthEmployee()).isZero();
        assertThat(PayrollCalculator.calculate(pay(11, 0, 0), r).healthEmployee()).isEqualTo(1);
        assertThat(PayrollCalculator.calculate(pay(30, 0, 0), r).healthEmployee()).isEqualTo(1);
        PayrollResult normal = PayrollCalculator.calculate(pay(300000, 20000, 10000), r);
        assertThat(normal.grossPay()).isEqualTo(330000);
        assertThat(normal.healthEmployee()).isEqualTo(16500);
        assertThat(normal.pensionEmployee()).isEqualTo(30195);
        assertThat(normal.employmentEmployee()).isEqualTo(1650);
    }

    /** 源泉所得税：課税対象額が区間の下限ちょうどなら、その区間の税額。下限より1円少なければ前の区間。 */
    @Test
    void withholdingBracketBoundaries() {
        assertThat(PayrollCalculator.calculate(pay(87999, 0, 0), noSocial()).withholdingTax()).isZero();
        assertThat(PayrollCalculator.calculate(pay(88000, 0, 0), noSocial()).withholdingTax()).isEqualTo(130);
        assertThat(PayrollCalculator.calculate(pay(109999, 0, 0), noSocial()).withholdingTax()).isEqualTo(130);
        assertThat(PayrollCalculator.calculate(pay(110000, 0, 0), noSocial()).withholdingTax()).isEqualTo(1400);
        assertThat(PayrollCalculator.calculate(pay(5000000, 0, 0), noSocial()).withholdingTax()).isEqualTo(1400);
    }

    /** 通勤手当は、非課税の上限まで課税対象額から引く（上限を超えた分は課税）。社会保険料の本人分も引く。 */
    @Test
    void taxableAmountSubtractsCommuteAndSocial() {
        PayrollResult under = PayrollCalculator.calculate(pay(100000, 0, 20000), noSocial());
        assertThat(under.taxableAmount()).isEqualTo(100000);
        PayrollResult over = PayrollCalculator.calculate(pay(100000, 0, 200000), noSocial());
        assertThat(over.taxableAmount()).isEqualTo(300000 - 150000);
        PayrollResult withSocial = PayrollCalculator.calculate(pay(300000, 0, 0), rules());
        assertThat(withSocial.taxableAmount()).isEqualTo(300000 - 15000 - 27450 - 1500);
    }

    /** 差引支給額＝総支給額−控除の合計。住民税を引く。マイナスになるときは断る。 */
    @Test
    void netPayAndNegativeNet() {
        PayrollInput in = new PayrollInput(300000, 20000, 10000, 12000, 0, 0, 0, 0, 0, 0, 20, BigDecimal.ZERO,
                BigDecimal.ZERO);
        PayrollResult r = PayrollCalculator.calculate(in, rules());
        assertThat(r.residentTax()).isEqualTo(12000);
        assertThat(r.totalDeductions()).isEqualTo(r.healthEmployee() + r.pensionEmployee() + r.employmentEmployee()
                + r.withholdingTax() + 12000);
        assertThat(r.netPay()).isEqualTo(r.grossPay() - r.totalDeductions());
        PayrollInput negative = new PayrollInput(1000, 0, 0, 5000, 0, 0, 0, 0, 0, 0, 20, BigDecimal.ZERO,
                BigDecimal.ZERO);
        assertThatThrownBy(() -> PayrollCalculator.calculate(negative, rules()))
                .isInstanceOf(BusinessRuleException.class).hasMessageContaining("マイナス");
    }

    /** 会社負担：健保・厚年・雇用・労災を、総支給額に掛ける。 */
    @Test
    void employerBurden() {
        PayrollResult r = PayrollCalculator.calculate(pay(300000, 20000, 10000), rules());
        assertThat(r.healthEmployer()).isEqualTo(16500);
        assertThat(r.pensionEmployer()).isEqualTo(30195);
        assertThat(r.employmentEmployer()).isEqualTo(2805);
        assertThat(r.workersCompEmployer()).isEqualTo(990);
    }

    /** 週40時間超で所定内から時間外に移った分は、月給に含まれているので、×1.00 の分を差し引き、割増の0.25だけを払う。 */
    @Test
    void shiftedScheduledMinutesArePaidOnlyThePremium() {
        // 時間単価2000円。所定内から移った8時間（480分）が、時間外 ×1.25 に入っている
        PayrollInput in = new PayrollInput(300000, 20000, 0, 0, 0, 480, 0, 0, 0, 0, 20, BigDecimal.ZERO,
                BigDecimal.ZERO, 480);
        PayrollResult r = PayrollCalculator.calculate(in, rules());
        assertThat(r.overtimePay()).isEqualTo(20000);
        assertThat(r.shiftedOffset()).isEqualTo(16000);
        assertThat(r.grossPay()).isEqualTo(320000 + 4000);
        // 移った分がなければ、差引はない
        assertThat(PayrollCalculator.calculate(minutes(0, 480, 0, 0, 0), rules()).shiftedOffset()).isZero();
    }

    /** 桁あふれは、500ではなく業務のエラーで断る。 */
    @Test
    void overflowIsRefusedAsBusinessError() {
        PayrollInput in = new PayrollInput(Integer.MAX_VALUE, Integer.MAX_VALUE, 0, 0, 0, 100000, 0, 0, 0, 0, 20,
                BigDecimal.ZERO, BigDecimal.ZERO);
        assertThatThrownBy(() -> PayrollCalculator.calculate(in, rules())).isInstanceOf(BusinessRuleException.class)
                .hasMessageContaining("大きすぎ");
    }

    /** 時間単価の表示値は、小数第3位を四捨五入する（2000.00625 → 2000.01）。 */
    @Test
    void hourlyRateIsRoundedHalfUpForDisplay() {
        assertThat(PayrollCalculator.calculate(pay(320001, 0, 0), rules()).hourlyRate()).isEqualByComparingTo("2000.01");
    }
}
