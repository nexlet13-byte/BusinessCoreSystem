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
import jp.businesscore.attendance.common.DayType;
import jp.businesscore.attendance.common.NotFoundException;
import jp.businesscore.attendance.employee.Employee;
import jp.businesscore.attendance.employee.EmployeeRepository;
import jp.businesscore.attendance.holiday.HolidayKind;
import jp.businesscore.attendance.request.AttendanceRequest;
import jp.businesscore.attendance.request.LeaveKind;
import jp.businesscore.attendance.request.RequestRepository;
import jp.businesscore.attendance.request.RequestStatus;
import jp.businesscore.attendance.request.WorkCalendar;
import jp.businesscore.attendance.summary.MonthTotals;
import jp.businesscore.attendance.workpattern.WorkPattern;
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

    /** 申請のリポジトリ（欠勤・代休の日数を読む）。 */
    private final RequestRepository requests;

    /** 勤務日の判定。 */
    private final WorkCalendar calendar;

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
     */
    public record View(MonthClosing closing, PayrollRun run, List<PayrollSlip> slips, Totals totals) {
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
     * @param requests        申請のリポジトリ
     * @param calendar        勤務日の判定
     * @param clock           時計
     */
    public PayrollService(MonthClosingService closingService, MonthClosingRepository closings,
                          PayrollRunRepository runs, PayrollSlipRepository slips,
                          EmployeePayrollProfileRepository profiles, PayrollSettingsService settingsService,
                          EmployeeRepository employees, RequestRepository requests, WorkCalendar calendar,
                          Clock clock) {
        this.closingService = closingService;
        this.closings = closings;
        this.runs = runs;
        this.slips = slips;
        this.profiles = profiles;
        this.settingsService = settingsService;
        this.employees = employees;
        this.requests = requests;
        this.calendar = calendar;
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
        return new View(closing, run, rows, new Totals(gross, deductions, net, employer));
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
        List<MonthClosingTotals> totals = closingService.totalsOf(closing.getId());
        if (totals.isEmpty()) {
            throw new BusinessRuleException("この月には、記録のある社員がいません。");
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
        Map<Long, Employee> employeeById = new HashMap<>();
        employees.findAllById(ids).forEach(e -> employeeById.put(e.getId(), e));
        Days days = days(month, ids, employeeById, settings.isCompensatoryPaid());

        PayrollRun run = runs.saveAndFlush(new PayrollRun(closing.getId(), month.atDay(1), actor.getId(),
                Instant.now(clock)));
        for (MonthClosingTotals t : totals) {
            EmployeePayrollProfile p = profileById.get(t.getEmployeeId());
            MonthTotals m = t.toTotals(month);
            Employee e = employeeById.get(t.getEmployeeId());
            PayrollInput in = new PayrollInput(p.getBaseSalary(), p.getFixedAllowance(), p.getCommuteAllowance(),
                    p.getResidentTax(), m.legalOvertime(), m.overtimeUpTo60(), m.over60(), m.holiday(), m.night(),
                    m.late() + m.early(), days.scheduled(e), days.absence(e.getId()), days.compensatory(e.getId()));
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
        PayrollRun run = runs.findById(runId).orElseThrow(() -> new NotFoundException("給与計算が見つかりません"));
        if (run.getVersion() != version) {
            throw new BusinessRuleException("他の人が先に更新しました。開き直してからやり直してください。");
        }
        if (run.isConfirmed()) {
            throw new BusinessRuleException("この月の給与は、すでに確定済みです。");
        }
        if (paymentDate == null) {
            throw new BusinessRuleException("支給日を入力してください。");
        }
        if (paymentDate.isBefore(run.getMonth())) {
            throw new BusinessRuleException("支給日は、対象の月の初日以後にしてください。");
        }
        MonthClosing closing = closings.findById(run.getClosingId())
                .orElseThrow(() -> new NotFoundException("締めが見つかりません"));
        if (!closing.isActive()) {
            throw new BusinessRuleException("この月の締めは再開されています。");
        }
        run.confirm(paymentDate, actor.getId(), Instant.now(clock));
        runs.flush();
    }

    /**
     * 月の所定労働日数と、欠勤・無給の代休の日数を、社員ごとにまとめて数える（社員の数で問い合わせが増えないように、
     * 会社の休日と欠勤・代休は月で1回ずつ読む）。
     *
     * @param month          月
     * @param ids            社員の主キー
     * @param employeeById   社員
     * @param compensatoryPaid 代休を有給にするか（有給なら代休は数えない）
     * @return 日数
     */
    private Days days(YearMonth month, List<Long> ids, Map<Long, Employee> employeeById, boolean compensatoryPaid) {
        LocalDate first = month.atDay(1);
        LocalDate last = month.atEndOfMonth();
        Map<LocalDate, HolidayKind> companyHolidays = calendar.companyHolidayKinds(first, last);
        Days days = new Days(calendar, companyHolidays, first, last);
        for (AttendanceRequest r : requests.findActiveLeavesForSummary(ids, first, last)) {
            boolean absence = r.getLeaveKind() == LeaveKind.ABSENCE;
            boolean compensatory = r.getLeaveKind() == LeaveKind.COMPENSATORY && !compensatoryPaid;
            if (r.getStatus() != RequestStatus.APPROVED || !(absence || compensatory)) {
                continue;
            }
            Employee e = employeeById.get(r.getEmployee().getId());
            LocalDate from = r.getLeaveStart().isBefore(first) ? first : r.getLeaveStart();
            LocalDate to = r.getLeaveEnd().isAfter(last) ? last : r.getLeaveEnd();
            BigDecimal count = BigDecimal.valueOf(days.workDays(e, from, to)).multiply(r.getLeaveUnit().getDaysPerDay());
            days.add(e.getId(), count, compensatory);
        }
        return days;
    }

    /** 月の日数の集計（所定労働日数は勤務区分ごとに数えて使い回す）。 */
    private static final class Days {

        /** 会社の休日。 */
        private final Map<LocalDate, HolidayKind> companyHolidays;

        /** 月の最初の日。 */
        private final LocalDate first;

        /** 月の最後の日。 */
        private final LocalDate last;

        /** 勤務区分ごとの、日の種類。 */
        private final Map<Long, Map<LocalDate, DayType>> typesByPattern = new HashMap<>();

        /** 社員ごとの欠勤の日数。 */
        private final Map<Long, BigDecimal> absence = new HashMap<>();

        /** 社員ごとの無給の代休の日数。 */
        private final Map<Long, BigDecimal> compensatory = new HashMap<>();

        /** 勤務日の判定（日の種類を作る）。 */
        private final WorkCalendar calendar;

        /**
         * 集計を作る。
         *
         * @param calendar        勤務日の判定（日の種類を作る）
         * @param companyHolidays 会社の休日
         * @param first           月の最初の日
         * @param last            月の最後の日
         */
        private Days(WorkCalendar calendar, Map<LocalDate, HolidayKind> companyHolidays, LocalDate first,
                     LocalDate last) {
            this.calendar = calendar;
            this.companyHolidays = companyHolidays;
            this.first = first;
            this.last = last;
        }

        /**
         * 社員の、月の所定労働日数を返す。
         *
         * @param e 社員
         * @return 日数
         */
        int scheduled(Employee e) {
            return workDays(e, first, last);
        }

        /**
         * 社員の、期間の勤務日（所定休日・法定休日・会社の休日を除く日）の数を返す。
         *
         * @param e    社員
         * @param from 最初の日
         * @param to   最後の日
         * @return 日数
         */
        int workDays(Employee e, LocalDate from, LocalDate to) {
            WorkPattern pattern = e.getWorkPattern();
            Map<LocalDate, DayType> types = typesByPattern.computeIfAbsent(pattern.getId(),
                    k -> calendar.dayTypes(pattern, companyHolidays, first, last));
            int n = 0;
            for (LocalDate d = from; !d.isAfter(to); d = d.plusDays(1)) {
                if (types.get(d) == DayType.WORK) {
                    n++;
                }
            }
            return n;
        }

        /**
         * 欠勤か無給の代休の日数を足す。
         *
         * @param employeeId   社員の主キー
         * @param count        日数
         * @param isCompensatory 代休なら true
         */
        void add(Long employeeId, BigDecimal count, boolean isCompensatory) {
            (isCompensatory ? compensatory : absence).merge(employeeId, count, BigDecimal::add);
        }

        /**
         * 社員の欠勤の日数を返す。
         *
         * @param employeeId 社員の主キー
         * @return 日数
         */
        BigDecimal absence(Long employeeId) {
            return absence.getOrDefault(employeeId, BigDecimal.ZERO);
        }

        /**
         * 社員の無給の代休の日数を返す。
         *
         * @param employeeId 社員の主キー
         * @return 日数
         */
        BigDecimal compensatory(Long employeeId) {
            return compensatory.getOrDefault(employeeId, BigDecimal.ZERO);
        }
    }
}
