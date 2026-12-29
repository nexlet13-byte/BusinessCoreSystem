package jp.businesscore.attendance.payroll;

import java.time.YearMonth;
import java.util.List;
import jp.businesscore.attendance.common.NotFoundException;
import jp.businesscore.attendance.employee.Employee;
import jp.businesscore.attendance.employee.EmployeeRepository;
import org.springframework.stereotype.Service;
import org.springframework.transaction.annotation.Transactional;

/**
 * 給与明細を取り出す（読むだけ）。社員は、確定した月の、自分の分だけ。管理者は、確定した月の全員分。
 * 見えないもの（他人の分・下書き・存在しない月）は、存在を漏らさないよう、どれも {@link NotFoundException}（404）にする。
 */
@Service
public class PayslipService {

    /** 給与計算のリポジトリ。 */
    private final PayrollRunRepository runs;

    /** 社員ごとの結果のリポジトリ。 */
    private final PayrollSlipRepository slips;

    /** 社員のリポジトリ。 */
    private final EmployeeRepository employees;

    /**
     * サービスを作る。
     *
     * @param runs      給与計算のリポジトリ
     * @param slips     社員ごとの結果のリポジトリ
     * @param employees 社員のリポジトリ
     */
    public PayslipService(PayrollRunRepository runs, PayrollSlipRepository slips, EmployeeRepository employees) {
        this.runs = runs;
        this.slips = slips;
        this.employees = employees;
    }

    /**
     * 本人の、確定した給与明細の一覧（新しい月から）。
     *
     * @param employeeNo ログイン中の社員の社員番号
     * @return 一覧
     */
    @Transactional(readOnly = true)
    public List<PayslipSummary> list(String employeeNo) {
        return slips.findConfirmedByEmployee(employee(employeeNo).getId());
    }

    /**
     * 本人の、ある月の給与明細。
     *
     * @param employeeNo ログイン中の社員の社員番号
     * @param month      月
     * @return 明細
     * @throws NotFoundException その月の確定した明細がないとき
     */
    @Transactional(readOnly = true)
    public PayslipView mine(String employeeNo, YearMonth month) {
        Long employeeId = employee(employeeNo).getId();
        PayrollRun run = runs.findByMonthAndStatus(month.atDay(1), PayrollStatus.CONFIRMED)
                .orElseThrow(() -> new NotFoundException("明細がありません"));
        PayrollSlip slip = slips.findById(new PayrollSlip.Key(run.getId(), employeeId))
                .orElseThrow(() -> new NotFoundException("明細がありません"));
        return PayslipView.of(run, slip);
    }

    /**
     * 管理者向け：確定した給与計算の、ある社員の明細。
     *
     * @param runId      給与計算の主キー
     * @param employeeId 社員の主キー
     * @return 明細
     * @throws NotFoundException 給与計算がない・確定していない・その社員の結果がないとき
     */
    @Transactional(readOnly = true)
    public PayslipView forAdmin(Long runId, Long employeeId) {
        PayrollRun run = confirmedRun(runId);
        PayrollSlip slip = slips.findById(new PayrollSlip.Key(run.getId(), employeeId))
                .orElseThrow(() -> new NotFoundException("明細がありません"));
        return PayslipView.of(run, slip);
    }

    /**
     * 管理者向け：確定した給与計算の、全員分の明細（社員番号の順）。
     *
     * @param runId 給与計算の主キー
     * @return 明細（1件以上）
     * @throws NotFoundException 給与計算がない・確定していない・結果が1件もないとき
     */
    @Transactional(readOnly = true)
    public List<PayslipView> allForAdmin(Long runId) {
        PayrollRun run = confirmedRun(runId);
        List<PayslipView> views = slips.findByRunIdOrderByEmployeeNo(run.getId()).stream()
                .map(s -> PayslipView.of(run, s)).toList();
        if (views.isEmpty()) {
            throw new NotFoundException("明細がありません");
        }
        return views;
    }

    /**
     * 確定した給与計算を取る。
     *
     * @param runId 給与計算の主キー
     * @return 給与計算
     * @throws NotFoundException ない・下書きのとき
     */
    private PayrollRun confirmedRun(Long runId) {
        return runs.findById(runId).filter(PayrollRun::isConfirmed)
                .orElseThrow(() -> new NotFoundException("給与計算がありません"));
    }

    /**
     * 社員番号から社員を取る。
     *
     * @param employeeNo 社員番号
     * @return 社員
     * @throws NotFoundException いないとき
     */
    private Employee employee(String employeeNo) {
        return employees.findByEmployeeNo(employeeNo).orElseThrow(() -> new NotFoundException("社員が見つかりません"));
    }
}
