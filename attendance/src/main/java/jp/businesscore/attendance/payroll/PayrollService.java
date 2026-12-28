package jp.businesscore.attendance.payroll;

import java.math.BigDecimal;
import java.time.Clock;
import java.time.Instant;
import java.time.LocalDate;
import java.time.YearMonth;
import java.util.HashMap;
import java.util.List;
import java.util.Map;
import java.util.Optional;
import java.util.stream.Collectors;
import jp.businesscore.attendance.closing.MonthClosing;
import jp.businesscore.attendance.closing.MonthClosingRepository;
import jp.businesscore.attendance.closing.MonthClosingService;
import jp.businesscore.attendance.closing.MonthClosingTotals;
import jp.businesscore.attendance.common.BusinessRuleException;
import jp.businesscore.attendance.common.NotFoundException;
import jp.businesscore.attendance.employee.Employee;
import jp.businesscore.attendance.employee.EmployeeRepository;
import jp.businesscore.attendance.summary.MonthTotals;
import org.springframework.stereotype.Service;
import org.springframework.transaction.annotation.Transactional;

/**
 * 給与の計算と確定（J5a）。締めた月の確定値（{@link MonthClosingTotals}）と、社員ごと・会社の設定から、社員ごとの
 * 給与を計算して保存する。下書きは計算し直せる。確定したものは変えられず、確定した給与がある月の締めは再開できない。
 */
@Service
@Transactional
public class PayrollService {

    /** 月の締めのサービス。 */
    private final MonthClosingService closingService;

    /** 月の締めのリポジトリ（締めの再開との競合を防ぐ排他ロックに使う）。 */
    private final MonthClosingRepository closings;

    /** 給与計算のリポジトリ。 */
    private final PayrollRunRepository runs;

    /** 社員ごとの給与の結果のリポジトリ。 */
    private final PayrollSlipRepository slips;

    /** 社員ごとの給与の設定のリポジトリ。 */
    private final EmployeePayrollProfileRepository profiles;

    /** 給与の設定のサービス。 */
    private final PayrollSettingsService settingsService;

    /** 社員のリポジトリ。 */
    private final EmployeeRepository employees;

    /** 時計。 */
    private final Clock clock;

    /**
     * 合計（画面の表の最後の行）。
     *
     * @param gross              総支給額の合計
     * @param deductions         本人の控除の合計
     * @param net                差引支給額の合計
     * @param employerInsurance  会社負担の合計（健保・厚年・雇用・労災）
     */
    public record Totals(long gross, long deductions, long net, long employerInsurance) {
    }

    /**
     * 画面に出す給与計算の状態。
     *
     * @param closing 月のいまの締め（締めていなければ null）
     * @param run     給与計算（まだなければ null）
     * @param slips   社員ごとの結果（社員番号の順）
     * @param totals  合計
     * @param stale   下書きを計算したあとに、給与の設定か社員の設定が変えられているか（変わっていれば、計算し直す）
     */
    public record View(MonthClosing closing, PayrollRun run, List<PayrollSlip> slips, Totals totals, boolean stale) {
    }

    /**
     * サービスを作る。
     *
     * @param closingService  月の締めのサービス
     * @param closings        月の締めのリポジトリ
     * @param runs            給与計算のリポジトリ
     * @param slips           結果のリポジトリ
     * @param profiles        社員ごとの給与の設定のリポジトリ
     * @param settingsService 給与の設定のサービス
     * @param employees       社員のリポジトリ
     * @param clock           時計
     */
    public PayrollService(MonthClosingService closingService, MonthClosingRepository closings,
                          PayrollRunRepository runs, PayrollSlipRepository slips,
                          EmployeePayrollProfileRepository profiles, PayrollSettingsService settingsService,
                          EmployeeRepository employees, Clock clock) {
        this.closingService = closingService;
        this.closings = closings;
        this.runs = runs;
        this.slips = slips;
        this.profiles = profiles;
        this.settingsService = settingsService;
        this.employees = employees;
        this.clock = clock;
    }

    /**
     * 月の給与計算の状態を返す。
     *
     * @param month 月
     * @return 状態
     */
    @Transactional(readOnly = true)
    public View view(YearMonth month) {
        MonthClosing closing = closingService.activeClosing(month).orElse(null);
        PayrollRun run = closing == null ? null : runs.findByClosingId(closing.getId()).orElse(null);
        List<PayrollSlip> rows = run == null ? List.of() : slips.findByRunIdOrderByEmployeeNo(run.getId());
        long gross = 0;
        long deductions = 0;
        long net = 0;
        long employer = 0;
        for (PayrollSlip s : rows) {
            gross += s.getGrossPay();
            deductions += s.getHealthEmployee() + s.getPensionEmployee() + s.getEmploymentEmployee()
                    + s.getWithholdingTax() + s.getResidentTax();
            net += s.getNetPay();
            employer += s.getHealthEmployer() + s.getPensionEmployer() + s.getEmploymentEmployer()
                    + s.getWorkersCompEmployer();
        }
        return new View(closing, run, rows, new Totals(gross, deductions, net, employer),
                run != null && !run.isConfirmed() && isStale(run, rows));
    }

    /**
     * 締めた月の給与を計算して、下書きとして保存する（下書きがあれば置き換える）。
     *
     * @param month   月
     * @param actorNo 計算する管理者の社員番号
     * @return 給与計算
     * @throws BusinessRuleException 月が締まっていないとき、確定した給与計算があるとき、給与の設定がない社員がいるとき、
     *                               差引支給額がマイナスの社員がいるとき
     */
    public PayrollRun calculate(YearMonth month, String actorNo) {
        Employee actor = employees.findByEmployeeNo(actorNo)
                .orElseThrow(() -> new NotFoundException("社員が見つかりません"));
        // 締めの再開・確定と競合しないよう、排他ロックを取ってから読む
        closings.lockExclusive();
        MonthClosing closing = closingService.activeClosing(month)
                .orElseThrow(() -> new BusinessRuleException("給与を計算できるのは、締めた月だけです。先に月を締めてください。"));
        Optional<PayrollRun> existing = runs.findByClosingId(closing.getId());
        if (existing.isPresent() && existing.get().isConfirmed()) {
            throw new BusinessRuleException("この月の給与は確定済みです。");
        }
        // 下書きを先に消す（消したあとに読み込むので、あとの処理は切り離された行を使わない）
        existing.ifPresent(r -> runs.discardDraft(closing.getId()));
        LocalDate monthEnd = month.atEndOfMonth();
        List<MonthClosingTotals> all = closingService.totalsOf(closing.getId());
        Map<Long, Employee> employeeById = new HashMap<>();
        employees.findAllById(all.stream().map(MonthClosingTotals::getEmployeeId).toList())
                .forEach(e -> employeeById.put(e.getId(), e));
        // 入社日が月末より後の社員は、その月の給与の対象にしない（締めは、締めた時点で有効な全社員を含むため）
        List<MonthClosingTotals> totals = all.stream().filter(t -> {
            LocalDate hired = employeeById.get(t.getEmployeeId()).getHiredOn();
            return hired == null || !hired.isAfter(monthEnd);
        }).toList();
        if (totals.isEmpty()) {
            throw new BusinessRuleException("この月には、給与の対象になる社員がいません。");
        }
        String legacy = totals.stream().filter(t -> !t.hasPayrollBasis())
                .map(t -> t.getEmployeeNo() + " " + t.getEmployeeName()).collect(Collectors.joining("、"));
        if (!legacy.isEmpty()) {
            throw new BusinessRuleException("この月は、給与の計算に使う値を保存する前に締められています。月の締めを再開して、"
                    + "締め直してください（対象：" + legacy + "）。");
        }
        List<Long> ids = totals.stream().map(MonthClosingTotals::getEmployeeId).toList();
        Map<Long, EmployeePayrollProfile> profileById = new HashMap<>();
        profiles.findByEmployeeIdIn(ids).forEach(p -> profileById.put(p.getEmployeeId(), p));
        String missing = totals.stream().filter(t -> !profileById.containsKey(t.getEmployeeId()))
                .map(t -> t.getEmployeeNo() + " " + t.getEmployeeName()).collect(Collectors.joining("、"));
        if (!missing.isEmpty()) {
            throw new BusinessRuleException("給与の設定がない社員がいます：" + missing);
        }
        PayrollSettings settings = settingsService.current();
        PayrollRules rules = settingsService.rules();

        PayrollRun run = runs.saveAndFlush(new PayrollRun(closing.getId(), month.atDay(1), actor.getId(),
                Instant.now(clock)));
        for (MonthClosingTotals t : totals) {
            EmployeePayrollProfile p = profileById.get(t.getEmployeeId());
            MonthTotals m = t.toTotals(month);
            BigDecimal unpaidCompensatory = settings.isCompensatoryPaid() ? BigDecimal.ZERO : t.getCompensatoryDays();
            PayrollInput in = new PayrollInput(p.getBaseSalary(), p.getFixedAllowance(), p.getCommuteAllowance(),
                    p.getResidentTax(), m.legalOvertime(), m.overtimeUpTo60(), m.over60(), m.holiday(), m.night(),
                    m.late() + m.early(), t.getScheduledDays(), t.getAbsenceDays(), unpaidCompensatory,
                    t.getShiftedScheduled());
            PayrollResult result;
            try {
                result = PayrollCalculator.calculate(in, rules);
            } catch (BusinessRuleException ex) {
                throw new BusinessRuleException(t.getEmployeeNo() + " " + t.getEmployeeName() + "：" + ex.getMessage());
            }
            slips.save(PayrollSlip.of(run.getId(), t.getEmployeeId(), t.getEmployeeNo(), t.getEmployeeName(), in,
                    result));
        }
        slips.flush();
        return run;
    }

    /**
     * 下書きの給与を確定する（以後、計算し直せない。確定した月の締めは再開できない）。
     *
     * @param runId       給与計算の主キー
     * @param version     画面を開いたときの版
     * @param paymentDate 支給日
     * @param actorNo     確定する管理者の社員番号
     * @throws BusinessRuleException 支給日がないとき・月の初日より前のとき、他の人が先に更新したとき、確定済みのとき、
     *                               締めが再開されているとき
     */
    public void confirm(Long runId, long version, LocalDate paymentDate, String actorNo) {
        Employee actor = employees.findByEmployeeNo(actorNo)
                .orElseThrow(() -> new NotFoundException("社員が見つかりません"));
        closings.lockExclusive();
        PayrollRun run = runs.findById(runId).orElseThrow(() -> new BusinessRuleException(
                "この給与計算は、計算し直されたか、破棄されました。画面を開き直してください。"));
        if (run.getVersion() != version) {
            throw new BusinessRuleException("他の人が先に更新しました。開き直してからやり直してください。");
        }
        if (run.isConfirmed()) {
            throw new BusinessRuleException("この月の給与は、すでに確定済みです。");
        }
        if (paymentDate == null) {
            throw new BusinessRuleException("支給日を入力してください。");
        }
        if (paymentDate.isBefore(run.getMonth()) || paymentDate.isAfter(run.getMonth().plusYears(1))) {
            throw new BusinessRuleException("支給日は、対象の月の初日から1年以内にしてください。");
        }
        MonthClosing closing = closings.findById(run.getClosingId())
                .orElseThrow(() -> new NotFoundException("締めが見つかりません"));
        if (!closing.isActive()) {
            throw new BusinessRuleException("この月の締めは再開されています。");
        }
        if (isStale(run, slips.findByRunIdOrderByEmployeeNo(run.getId()))) {
            throw new BusinessRuleException("計算したあとに、給与の設定か社員の給与設定が変えられています。計算し直してから確定してください。");
        }
        run.confirm(paymentDate, actor.getId(), Instant.now(clock));
        runs.flush();
    }

    /**
     * 下書きを計算したあとに、会社の給与の設定か、対象の社員の給与設定が変えられたかを返す。
     *
     * @param run  給与計算
     * @param rows 社員ごとの結果
     * @return 変えられていれば true
     */
    private boolean isStale(PayrollRun run, List<PayrollSlip> rows) {
        if (settingsService.current().getUpdatedAt().isAfter(run.getCalculatedAt())) {
            return true;
        }
        if (rows.isEmpty()) {
            return false;
        }
        return profiles.findByEmployeeIdIn(rows.stream().map(PayrollSlip::getEmployeeId).toList()).stream()
                .anyMatch(p -> p.getUpdatedAt().isAfter(run.getCalculatedAt()));
    }
}
