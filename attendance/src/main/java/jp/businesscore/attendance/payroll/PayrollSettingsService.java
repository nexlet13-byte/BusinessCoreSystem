package jp.businesscore.attendance.payroll;

import java.math.BigDecimal;
import java.time.Clock;
import java.time.Instant;
import java.util.ArrayList;
import java.util.List;
import jp.businesscore.attendance.closing.MonthClosingRepository;
import jp.businesscore.attendance.common.BusinessRuleException;
import jp.businesscore.attendance.common.NotFoundException;
import jp.businesscore.attendance.employee.Employee;
import jp.businesscore.attendance.employee.EmployeeRepository;
import org.springframework.stereotype.Service;
import org.springframework.transaction.annotation.Transactional;

/** 給与の設定（率・時間・代休の扱い・源泉所得税のサンプルの区間表）の読み書き。値の検査もここで行う。 */
@Service
@Transactional
public class PayrollSettingsService {

    /** 月平均所定労働時間の上限。 */
    static final BigDecimal MAX_HOURS = new BigDecimal("300");

    /** 区間表に書ける行数の上限。 */
    static final int MAX_BRACKETS = 100;

    /** 給与の設定のリポジトリ。 */
    private final PayrollSettingsRepository settings;

    /** 区間表のリポジトリ。 */
    private final PayrollTaxBracketRepository brackets;

    /** 社員のリポジトリ。 */
    private final EmployeeRepository employees;

    /** 月の締めのリポジトリ（給与の計算・確定と同じ排他ロックを取る）。 */
    private final MonthClosingRepository closings;

    /** 時計。 */
    private final Clock clock;

    /**
     * サービスを作る。
     *
     * @param settings  給与の設定のリポジトリ
     * @param brackets  区間表のリポジトリ
     * @param employees 社員のリポジトリ
     * @param closings  月の締めのリポジトリ
     * @param clock     時計
     */
    public PayrollSettingsService(PayrollSettingsRepository settings, PayrollTaxBracketRepository brackets,
                                  EmployeeRepository employees, MonthClosingRepository closings, Clock clock) {
        this.settings = settings;
        this.brackets = brackets;
        this.employees = employees;
        this.closings = closings;
        this.clock = clock;
    }

    /**
     * 現在の設定を返す。
     *
     * @return 設定
     * @throws NotFoundException 設定の行がないとき（マイグレーションが作るので、通常は起きない）
     */
    @Transactional(readOnly = true)
    public PayrollSettings current() {
        return settings.findById(PayrollSettings.ID)
                .orElseThrow(() -> new NotFoundException("給与の設定が見つかりません"));
    }

    /**
     * 源泉所得税の区間表を返す（下限の昇順）。
     *
     * @return 区間の一覧
     */
    @Transactional(readOnly = true)
    public List<PayrollRules.Bracket> brackets() {
        return brackets.findAllByOrderByLowerBoundAsc().stream()
                .map(b -> new PayrollRules.Bracket(b.getLowerBound(), b.getTax())).toList();
    }

    /**
     * 区間表を、画面の入力欄の形（1行に「下限,税額」）の文字列にして返す。
     *
     * @return 文字列
     */
    @Transactional(readOnly = true)
    public String bracketsText() {
        StringBuilder sb = new StringBuilder();
        for (PayrollRules.Bracket b : brackets()) {
            sb.append(b.lowerBound()).append(',').append(b.tax()).append('\n');
        }
        return sb.toString();
    }

    /**
     * 計算に使う規則を返す。
     *
     * @return 規則
     */
    @Transactional(readOnly = true)
    public PayrollRules rules() {
        return current().toRules(brackets());
    }

    /**
     * 設定と区間表を変更する。
     *
     * @param v            新しい設定の値
     * @param bracketsText 区間表（1行に「下限,税額」。下限は0から始まり、昇順）
     * @param version      画面を開いたときの版
     * @param employeeNo   変更する管理者の社員番号
     * @throws BusinessRuleException 値が範囲外のとき、区間表が正しくないとき、他の人が先に変更したとき
     */
    public void update(PayrollSettings.Values v, String bracketsText, long version, String employeeNo) {
        validate(v);
        List<PayrollRules.Bracket> parsed = parseBrackets(bracketsText);
        // 給与の計算・確定が、率と区間表を読んでいる間に、書き換えない
        closings.lockExclusive();
        PayrollSettings s = current();
        if (s.getVersion() != version) {
            throw new BusinessRuleException("他の人が先に変更しました。開き直してからやり直してください。");
        }
        Employee by = employees.findByEmployeeNo(employeeNo)
                .orElseThrow(() -> new NotFoundException("社員が見つかりません"));
        s.update(v, by.getId(), Instant.now(clock));
        brackets.deleteAllInBatch();
        brackets.saveAll(parsed.stream().map(b -> new PayrollTaxBracket(b.lowerBound(), b.tax())).toList());
        settings.flush();
    }

    /**
     * 設定の値を検査する。
     *
     * @param v 値
     * @throws BusinessRuleException 範囲外のとき
     */
    private static void validate(PayrollSettings.Values v) {
        if (v.avgMonthlyHours() == null || v.avgMonthlyHours().compareTo(BigDecimal.ONE) < 0
                || v.avgMonthlyHours().compareTo(MAX_HOURS) > 0 || v.avgMonthlyHours().scale() > 1) {
            throw new BusinessRuleException("月平均所定労働時間は、1以上300以下で、小数第1位までで指定してください。");
        }
        for (BigDecimal rate : new BigDecimal[] {v.healthEmployee(), v.pensionEmployee(), v.employmentEmployee(),
            v.healthEmployer(), v.pensionEmployer(), v.employmentEmployer(), v.workersComp()}) {
            if (rate == null || rate.signum() < 0 || rate.compareTo(BigDecimal.ONE) > 0 || rate.scale() > 5) {
                throw new BusinessRuleException("率は、0〜100%の範囲で、小数第3位まで（％）で指定してください。");
            }
        }
        if (v.commuteNontaxableLimit() < 0) {
            throw new BusinessRuleException("通勤手当の非課税の上限は、0以上で指定してください。");
        }
    }

    /**
     * 区間表の入力を読む（1行に「下限,税額」。空行は無視）。
     *
     * @param text 入力
     * @return 区間の一覧
     * @throws BusinessRuleException 形式が正しくないとき、下限が0から始まらないとき、下限が昇順でないとき
     */
    static List<PayrollRules.Bracket> parseBrackets(String text) {
        List<PayrollRules.Bracket> result = new ArrayList<>();
        String source = text == null ? "" : text;
        for (String raw : source.split("\\R")) {
            String line = raw.strip();
            if (line.isEmpty()) {
                continue;
            }
            String[] parts = line.split("[,\\s]+");
            if (parts.length != 2) {
                throw new BusinessRuleException("区間表は、1行に「下限,税額」の形で入力してください（" + line + "）。");
            }
            try {
                int lower = Integer.parseInt(parts[0]);
                int tax = Integer.parseInt(parts[1]);
                if (lower < 0 || tax < 0) {
                    throw new BusinessRuleException("区間表の下限と税額は、0以上にしてください（" + line + "）。");
                }
                result.add(new PayrollRules.Bracket(lower, tax));
            } catch (NumberFormatException e) {
                throw new BusinessRuleException("区間表の下限と税額は、整数で入力してください（" + line + "）。");
            }
        }
        if (result.isEmpty() || result.size() > MAX_BRACKETS) {
            throw new BusinessRuleException("区間表は、1〜" + MAX_BRACKETS + "行で入力してください。");
        }
        if (result.get(0).lowerBound() != 0) {
            throw new BusinessRuleException("区間表の最初の下限は、0にしてください。");
        }
        for (int i = 1; i < result.size(); i++) {
            if (result.get(i).lowerBound() <= result.get(i - 1).lowerBound()) {
                throw new BusinessRuleException("区間表の下限は、上から順に大きくしてください（"
                        + result.get(i).lowerBound() + "）。");
            }
        }
        return result;
    }
}
