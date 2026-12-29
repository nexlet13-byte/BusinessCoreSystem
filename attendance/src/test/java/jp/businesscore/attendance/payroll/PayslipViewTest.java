package jp.businesscore.attendance.payroll;

import static org.assertj.core.api.Assertions.assertThat;

import java.math.BigDecimal;
import java.time.Instant;
import java.time.LocalDate;
import java.util.ArrayList;
import java.util.List;
import org.junit.jupiter.api.Test;

/** 給与明細の表示用データ（{@link PayslipView#of}）の項目・数字・書式を、全項目に別々の値を入れて確かめる。 */
class PayslipViewTest {

    /**
     * 全項目に別々の値を入れた明細を作る。
     *
     * @param unpaidCompensatory 無給として控除した代休の日数
     * @param taken              取った代休の日数
     * @return 明細
     */
    private static PayslipView view(String unpaidCompensatory, String taken) {
        PayrollRun run = new PayrollRun(7L, LocalDate.of(2026, 12, 1), 1L, Instant.parse("2027-01-05T00:00:00Z"));
        run.confirm(LocalDate.of(2027, 1, 25), 1L, Instant.parse("2027-01-06T00:00:00Z"));
        PayrollInput in = new PayrollInput(300_000, 20_000, 12_000, 15_000, 90, 725, 3_700, 480, 190, 75, 20,
                new BigDecimal("0.5"), new BigDecimal(unpaidCompensatory), 30);
        PayrollResult r = new PayrollResult(new BigDecimal("2125.00"), 2_813, 28_438, 40_000, 21_000, 1_583, 7_500,
                2_400, 414_059, 18_823, 34_404, 1_882, 309_350, 9_160, 15_000, 334_790, 11_111, 22_222, 3_333, 4_444,
                1_875);
        PayrollSlip slip = PayrollSlip.of(run.getId(), 9L, "E0001", "髙橋　太郎", in, r);
        return PayslipView.of(run, slip, new BigDecimal(taken));
    }

    /**
     * 項目名と値を「名前=値」の並びにする。
     *
     * @param lines 項目
     * @return 並び
     */
    private static List<String> pairs(List<PayslipView.Line> lines) {
        return lines.stream().map(l -> l.label() + "=" + l.value()).toList();
    }

    /**
     * 3桁区切りの数字を、数に戻す。
     *
     * @param text 例「-1,875」
     * @return 数
     */
    private static long number(String text) {
        return Long.parseLong(text.replace(",", ""));
    }

    @Test
    void showsEveryItemWithItsOwnValue() {
        PayslipView v = view("0", "1");

        assertThat(v.monthLabel()).isEqualTo("2026年12月分");
        assertThat(v.paymentDate()).isEqualTo("2027年1月25日");
        assertThat(v.employeeNo()).isEqualTo("E0001");
        assertThat(v.employeeName()).isEqualTo("髙橋　太郎");
        assertThat(pairs(v.attendance())).containsExactly("所定労働日数=20 日", "欠勤日数=0.5 日", "代休日数=1 日",
                "法定内残業=1:30", "時間外（60時間以内）=12:05", "時間外（60時間超）=61:40", "休日労働=8:00", "深夜=3:10",
                "遅刻・早退=1:15");
        assertThat(pairs(v.earnings())).containsExactly("基本給=300,000", "固定手当=20,000", "通勤手当=12,000",
                "法定内残業手当=2,813", "時間外手当=28,438", "時間外手当（60時間超）=40,000", "休日労働手当=21,000",
                "深夜手当=1,583", "欠勤控除=-7,500", "遅刻・早退控除=-2,400", "週40時間の調整=-1,875");
        assertThat(v.gross()).isEqualTo("414,059");
        assertThat(pairs(v.deductions())).containsExactly("健康保険=18,823", "厚生年金=34,404", "雇用保険=1,882",
                "源泉所得税=9,160", "住民税=15,000");
        assertThat(v.totalDeductions()).isEqualTo("79,269");
        assertThat(v.net()).isEqualTo("334,790");
        assertThat(v.taxable()).isEqualTo("309,350");
    }

    @Test
    void totalsAddUp() {
        PayslipView v = view("0", "0");

        long earnings = v.earnings().stream().mapToLong(l -> number(l.value())).sum();
        long deductions = v.deductions().stream().mapToLong(l -> number(l.value())).sum();
        assertThat(earnings).isEqualTo(number(v.gross()));
        assertThat(deductions).isEqualTo(number(v.totalDeductions()));
        assertThat(number(v.gross()) - number(v.totalDeductions())).isEqualTo(number(v.net()));
    }

    @Test
    void neverShowsEmployerCosts() {
        PayslipView v = view("0", "0");
        List<String> all = new ArrayList<>(pairs(v.attendance()));
        all.addAll(pairs(v.earnings()));
        all.addAll(pairs(v.deductions()));
        all.addAll(List.of(v.gross(), v.totalDeductions(), v.net(), v.taxable()));
        String text = String.join("\n", all);

        // 会社負担の4つ（健保・厚年・雇用・労災）の金額は、どれも明細に出ない
        assertThat(text).doesNotContain("11,111", "22,222", "3,333", "4,444").doesNotContain("会社").doesNotContain("労災");
    }

    @Test
    void unpaidCompensatoryLeaveIsLabeledInTheDeduction() {
        assertThat(pairs(view("0", "1").earnings())).contains("欠勤控除=-7,500");
        PayslipView unpaid = view("1", "1");

        assertThat(pairs(unpaid.earnings())).contains("欠勤・代休控除=-7,500").doesNotContain("欠勤控除=-7,500");
        assertThat(pairs(unpaid.attendance())).contains("代休日数=1 日");
    }

    @Test
    void fileNamesKeepOnlyAsciiLettersDigitsHyphenAndUnderscore() {
        assertThat(PayslipDownload.safe("E-001_a")).isEqualTo("E-001_a");
        assertThat(PayslipDownload.safe("E/1 \"あ\r\n;x")).isEqualTo("E_1______x");
    }

    @Test
    void compensatoryDaysShowTheDaysTakenEvenWhenPaid() {
        // 有給の設定では、結果に残る無給の代休は 0 日でも、取った日数を出す
        assertThat(pairs(view("0", "1.5").attendance())).contains("代休日数=1.5 日");
        assertThat(pairs(view("0", "0").attendance())).contains("代休日数=0 日");
    }
}
