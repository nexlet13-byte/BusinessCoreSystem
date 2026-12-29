package jp.businesscore.attendance.payroll;

import java.time.Clock;
import java.time.Instant;
import java.util.HashMap;
import java.util.List;
import java.util.Map;
import jp.businesscore.attendance.closing.MonthClosingRepository;
import jp.businesscore.attendance.common.BusinessRuleException;
import jp.businesscore.attendance.common.NotFoundException;
import jp.businesscore.attendance.employee.Employee;
import jp.businesscore.attendance.employee.EmployeeRepository;
import org.springframework.stereotype.Service;
import org.springframework.transaction.annotation.Transactional;

/** 社員ごとの給与の設定（月給・手当・住民税）の読み書き。 */
@Service
@Transactional
public class PayrollProfileService {

    /** 1つの金額の上限（円）。 */
    public static final int MAX_AMOUNT = 99_999_999;

    /** 社員の給与の設定のリポジトリ。 */
    private final EmployeePayrollProfileRepository profiles;

    /** 社員のリポジトリ。 */
    private final EmployeeRepository employees;

    /** 月の締めのリポジトリ（給与の計算・確定と同じ排他ロックを取る）。 */
    private final MonthClosingRepository closings;

    /** 時計。 */
    private final Clock clock;

    /**
     * 一覧の1行（社員と、その設定。設定がなければ null）。
     *
     * @param employee 社員
     * @param profile  給与の設定（未設定なら null）
     */
    public record Row(Employee employee, EmployeePayrollProfile profile) {
    }

    /**
     * サービスを作る。
     *
     * @param profiles  社員の給与の設定のリポジトリ
     * @param employees 社員のリポジトリ
     * @param closings  月の締めのリポジトリ
     * @param clock     時計
     */
    public PayrollProfileService(EmployeePayrollProfileRepository profiles, EmployeeRepository employees,
                                 MonthClosingRepository closings, Clock clock) {
        this.profiles = profiles;
        this.employees = employees;
        this.closings = closings;
        this.clock = clock;
    }

    /**
     * 社員と、その給与の設定の一覧を返す（社員番号の順。無効な社員も含める。その月に記録があれば、給与の対象になるため）。
     *
     * @return 一覧
     */
    @Transactional(readOnly = true)
    public List<Row> rows() {
        List<Employee> active = employees.findAllByOrderByEmployeeNo();
        Map<Long, EmployeePayrollProfile> byEmployee = new HashMap<>();
        if (!active.isEmpty()) {
            profiles.findByEmployeeIdIn(active.stream().map(Employee::getId).toList())
                    .forEach(p -> byEmployee.put(p.getEmployeeId(), p));
        }
        return active.stream().map(e -> new Row(e, byEmployee.get(e.getId()))).toList();
    }

    /**
     * 社員の給与の設定を保存する（なければ作る）。
     *
     * @param employeeId  社員の主キー
     * @param baseSalary  基本給
     * @param fixed       固定手当
     * @param commute     通勤手当
     * @param residentTax 住民税の月額
     * @param version     画面を開いたときの版（まだ設定がなければ null）
     * @param actorNo     変更する管理者の社員番号
     * @throws BusinessRuleException 金額が範囲外のとき、他の人が先に変更したとき
     */
    public void save(Long employeeId, int baseSalary, int fixed, int commute, int residentTax, Long version,
                     String actorNo) {
        for (int amount : new int[] {baseSalary, fixed, commute, residentTax}) {
            if (amount < 0 || amount > MAX_AMOUNT) {
                throw new BusinessRuleException("金額は、0以上" + MAX_AMOUNT + "以下の整数（円）で指定してください。");
            }
        }
        employees.findById(employeeId).orElseThrow(() -> new NotFoundException("社員が見つかりません"));
        // 給与の計算・確定と同時に動かない
        closings.lockExclusive();
        Employee actor = employees.findByEmployeeNo(actorNo)
                .orElseThrow(() -> new NotFoundException("社員が見つかりません"));
        Instant now = Instant.now(clock);
        EmployeePayrollProfile existing = profiles.findById(employeeId).orElse(null);
        if (existing == null) {
            profiles.saveAndFlush(new EmployeePayrollProfile(employeeId, baseSalary, fixed, commute, residentTax,
                    actor.getId(), now));
            return;
        }
        if (version == null || existing.getVersion() != version) {
            throw new BusinessRuleException("他の人が先に変更しました。開き直してからやり直してください。");
        }
        existing.update(baseSalary, fixed, commute, residentTax, actor.getId(), now);
        profiles.flush();
    }
}
