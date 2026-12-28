package jp.businesscore.attendance.summary;

import jp.businesscore.attendance.common.DayType;
import java.time.Clock;
import java.time.DayOfWeek;
import java.time.Instant;
import java.time.LocalDate;
import java.time.LocalDateTime;
import java.time.LocalTime;
import java.time.ZoneId;
import java.time.YearMonth;
import java.time.temporal.TemporalAdjusters;
import java.util.ArrayList;
import java.util.Collection;
import java.util.HashMap;
import java.util.HashSet;
import java.util.List;
import java.util.Map;
import java.util.Set;
import jp.businesscore.attendance.common.DayType;
import jp.businesscore.attendance.common.NotFoundException;
import jp.businesscore.attendance.employee.Employee;
import jp.businesscore.attendance.employee.EmployeeRepository;
import jp.businesscore.attendance.holiday.HolidayKind;
import jp.businesscore.attendance.labor.LaborAgreementService;
import jp.businesscore.attendance.labor.LaborAgreementSettings;
import jp.businesscore.attendance.punch.WorkSession;
import jp.businesscore.attendance.punch.WorkSessionRepository;
import jp.businesscore.attendance.request.AttendanceRequest;
import jp.businesscore.attendance.request.RequestRepository;
import jp.businesscore.attendance.request.RequestStatus;
import jp.businesscore.attendance.request.WorkCalendar;
import org.springframework.beans.factory.annotation.Value;
import org.springframework.stereotype.Service;
import org.springframework.transaction.annotation.Transactional;

/**
 * 月次の集計（読むだけ）。打刻・会社の休日・時間外／休日労働の申請を、期間でまとめて読み、
 * {@link MonthlyCalculator} と {@link OvertimeLimits} で計算する。社員が増えても、問い合わせは増えない。
 *
 * <p>36協定の判定のため、対象の月の前（年の起算月から。2〜6か月平均のため最大5か月前まで）も計算する。
 * 集計は、見るたびに計算し直す（締めた月の確定値は、月の締め〔J4b〕で持つ）。
 */
@Service
@Transactional(readOnly = true)
public class SummaryService {

    /** 社員のリポジトリ。 */
    private final EmployeeRepository employees;

    /** 勤務の記録のリポジトリ。 */
    private final WorkSessionRepository sessions;

    /** 申請のリポジトリ。 */
    private final RequestRepository requests;

    /** 勤務日の判定。 */
    private final WorkCalendar calendar;

    /** 36協定の設定。 */
    private final LaborAgreementService labor;

    /** 時計（タイムゾーンに使う）。 */
    private final Clock clock;

    /** 週の起算の曜日（週40時間を数える週の始まり。既定は月曜）。 */
    private final DayOfWeek weekStart;

    /**
     * サービスを作る。
     *
     * @param employees 社員のリポジトリ
     * @param sessions  勤務の記録のリポジトリ
     * @param requests  申請のリポジトリ
     * @param calendar  勤務日の判定
     * @param labor     36協定の設定
     * @param clock     時計
     * @param weekStart 週の起算の曜日（設定 {@code attendance.summary.week-start}。既定は MONDAY）
     */
    public SummaryService(EmployeeRepository employees, WorkSessionRepository sessions, RequestRepository requests,
                          WorkCalendar calendar, LaborAgreementService labor, Clock clock,
                          @Value("${attendance.summary.week-start:MONDAY}") DayOfWeek weekStart) {
        this.employees = employees;
        this.sessions = sessions;
        this.requests = requests;
        this.calendar = calendar;
        this.labor = labor;
        this.clock = clock;
        this.weekStart = weekStart;
    }

    /**
     * 本人の月次を返す。
     *
     * @param employeeNo 社員番号
     * @param month      月
     * @return 集計
     */
    public EmployeeSummary forEmployeeNo(String employeeNo, YearMonth month) {
        Employee e = employees.findByEmployeeNo(employeeNo)
                .orElseThrow(() -> new NotFoundException("社員が見つかりません"));
        return compute(List.of(e), month).get(0);
    }

    /**
     * 社員の月次を返す（管理者の画面用）。
     *
     * @param employeeId 社員の主キー
     * @param month      月
     * @return 集計
     */
    public EmployeeSummary forEmployeeId(Long employeeId, YearMonth month) {
        Employee e = employees.findById(employeeId).orElseThrow(() -> new NotFoundException("社員が見つかりません"));
        return compute(List.of(e), month).get(0);
    }

    /**
     * 有効な全社員の月次を、社員番号の順で返す（管理者の一覧用）。
     *
     * @param month 月
     * @return 集計の一覧
     */
    public List<EmployeeSummary> forAll(YearMonth month) {
        List<Employee> active = new ArrayList<>();
        for (Employee e : employees.findAllByOrderByEmployeeNo()) {
            if (e.isActive()) {
                active.add(e);
            }
        }
        return compute(active, month);
    }

    /**
     * 月の締めの確定値にする集計を返す。有効な社員に加え、その月に記録がある無効な社員も含める。
     *
     * @param month 月
     * @return 集計の一覧（社員番号の順）
     */
    public List<EmployeeSummary> forClosing(YearMonth month) {
        LocalTime boundary = labor.current().getDayBoundary();
        ZoneId zone = clock.getZone();
        Set<Long> withSessions = new HashSet<>(sessions.findEmployeeIdsWithSessions(
                month.atDay(1).atTime(boundary).atZone(zone).toInstant(),
                month.plusMonths(1).atDay(1).atTime(boundary).atZone(zone).toInstant()));
        List<Employee> targets = new ArrayList<>();
        for (Employee e : employees.findAllByOrderByEmployeeNo()) {
            if (e.isActive() || withSessions.contains(e.getId())) {
                targets.add(e);
            }
        }
        return compute(targets, month);
    }

    /**
     * 社員たちの月次を、まとめて読んで計算する。
     *
     * @param emps  社員（勤務区分を読み込み済み、または、トランザクション内で読める）
     * @param month 月
     * @return 集計（社員の順）
     */
    private List<EmployeeSummary> compute(List<Employee> emps, YearMonth month) {
        if (emps.isEmpty()) {
            return List.of();
        }
        LaborAgreementSettings settings = labor.current();
        YearMonth yearStart = OvertimeLimits.yearStart(month, settings.getYearStartMonth());
        YearMonth first = yearStart.isBefore(month.minusMonths(5)) ? yearStart : month.minusMonths(5);
        LocalDate from = first.atDay(1).with(TemporalAdjusters.previousOrSame(weekStart));
        LocalDate to = month.atEndOfMonth();

        Set<Long> ids = new HashSet<>();
        for (Employee e : emps) {
            ids.add(e.getId());
        }
        ZoneId zone = clock.getZone();
        LocalTime boundary = settings.getDayBoundary();
        Map<Long, Map<LocalDate, List<WorkSession>>> sessionMap = groupSessions(
                sessions.findForSummary(ids, from.atTime(boundary).atZone(zone).toInstant(),
                        to.plusDays(2).atTime(boundary).atZone(zone).toInstant()), boundary, zone);
        List<AttendanceRequest> overtimeList = requests.findActiveOvertimesForSummary(ids, from, to);
        Map<Long, Map<LocalDate, int[]>> overtimeMap = groupOvertimes(overtimeList);
        Map<Long, List<AttendanceRequest>> approvedInMonth = approvedInMonthByEmployee(overtimeList, month);
        Instant now = clock.instant();
        Map<Long, Set<LocalDate>> leaveMap = groupLeaves(requests.findActiveLeavesForSummary(ids, from, to), from, to);
        Map<LocalDate, HolidayKind> holidayKinds = calendar.companyHolidayKinds(from, to);

        DailyCalculator daily = new DailyCalculator(zone);
        MonthlyCalculator monthly = new MonthlyCalculator(daily, weekStart);
        List<EmployeeSummary> out = new ArrayList<>();
        for (Employee e : emps) {
            Map<LocalDate, DayType> types = calendar.dayTypes(e.getWorkPattern(), holidayKinds, from, to.plusDays(1));
            Map<LocalDate, List<WorkSession>> byDate = sessionMap.getOrDefault(e.getId(), Map.of());
            Set<LocalDate> leaves = leaveMap.getOrDefault(e.getId(), Set.of());
            Map<LocalDate, int[]> overtimes = overtimeMap.getOrDefault(e.getId(), Map.of());
            List<DayInput> inputs = new ArrayList<>();
            Map<LocalDate, List<Interval>> intervalsByDate = new HashMap<>();
            Map<LocalDate, Integer> approved = new HashMap<>();
            Map<LocalDate, Integer> pending = new HashMap<>();
            for (Map.Entry<LocalDate, DayType> t : types.entrySet()) {
                LocalDate d = t.getKey();
                if (d.isAfter(to)) {
                    continue;
                }
                List<Interval> ivs = new ArrayList<>();
                boolean open = false;
                for (WorkSession s : byDate.getOrDefault(d, List.of())) {
                    if (s.getClockOut() == null) {
                        open = true;
                    } else {
                        ivs.add(new Interval(s.getClockIn(), s.getClockOut()));
                    }
                }
                intervalsByDate.put(d, ivs);
                inputs.add(new DayInput(d, t.getValue(), types.get(d.plusDays(1)), ivs, open, leaves.contains(d)));
                int[] o = overtimes.get(d);
                if (o != null) {
                    approved.put(d, o[0]);
                    pending.put(d, o[1]);
                }
            }
            List<DayResult> results = monthly.calculate(inputs, WorkRule.of(e.getWorkPattern()), approved, pending);
            Map<YearMonth, MonthTotals> totals = MonthlyCalculator.totals(results);
            List<DayRow> rows = new ArrayList<>();
            for (DayResult r : results) {
                if (YearMonth.from(r.date()).equals(month)) {
                    rows.add(new DayRow(r, intervalsByDate.get(r.date())));
                }
            }
            LimitResult limit = OvertimeLimits.evaluate(totals, month, settings.isHasSpecialClause(),
                    settings.getYearStartMonth());
            out.add(new EmployeeSummary(e.getId(), e.getEmployeeNo(), e.getName(), month, rows,
                    totals.getOrDefault(month, MonthTotals.empty(month)), limit, e.isActive(),
                    unbacked(approvedInMonth.getOrDefault(e.getId(), List.of()), byDate, now)));
        }
        return out;
    }

    /**
     * 対象の月の、承認済みの時間外・休日労働の申請を、社員ごとにまとめる（取り消された申請と申請中は含まれない）。
     *
     * @param overtimes 有効な時間外・休日労働の申請（複数の社員・複数の月を含んでよい）
     * @param month     対象の月（申請の日付の月）
     * @return 社員の主キー → 申請
     */
    private static Map<Long, List<AttendanceRequest>> approvedInMonthByEmployee(List<AttendanceRequest> overtimes,
                                                                                YearMonth month) {
        Map<Long, List<AttendanceRequest>> map = new HashMap<>();
        for (AttendanceRequest r : overtimes) {
            if (r.getStatus() == RequestStatus.APPROVED && YearMonth.from(r.getOvertimeDate()).equals(month)) {
                map.computeIfAbsent(r.getEmployee().getId(), k -> new ArrayList<>()).add(r);
            }
        }
        return map;
    }

    /**
     * 申請のうち、打刻で覆われない分がある件数を数える。まだ終わっていない申請（事前など）は、打刻がなくて当然なので数えない。
     * 退勤していない記録は覆わない。
     *
     * @param approved 社員の、対象の月の承認済みの申請
     * @param byDate   その社員の、勤務日ごとの記録（月の翌日の勤務日までを含む。日付の境界をまたぐ申請のため）
     * @param now      いまの時刻
     * @return 件数
     */
    private static int unbacked(List<AttendanceRequest> approved, Map<LocalDate, List<WorkSession>> byDate,
                                Instant now) {
        List<Interval> all = new ArrayList<>();
        for (List<WorkSession> day : byDate.values()) {
            for (WorkSession w : day) {
                if (w.getClockOut() != null) {
                    all.add(new Interval(w.getClockIn(), w.getClockOut()));
                }
            }
        }
        int count = 0;
        for (AttendanceRequest r : approved) {
            if (!r.getOvertimeEnd().isAfter(now)
                    && PunchCoverage.uncoveredMinutes(r.getOvertimeStart(), r.getOvertimeEnd(), all) > 0) {
                count++;
            }
        }
        return count;
    }

    /**
     * 記録を、社員・勤務日ごとに分ける。勤務日は、出勤の時刻から日付の境界を引いた日付。
     *
     * @param list     記録
     * @param boundary 日付の境界
     * @param zone     タイムゾーン
     * @return 社員の主キー → 勤務日 → 記録
     */
    private static Map<Long, Map<LocalDate, List<WorkSession>>> groupSessions(List<WorkSession> list,
                                                                              LocalTime boundary, ZoneId zone) {
        Map<Long, Map<LocalDate, List<WorkSession>>> map = new HashMap<>();
        for (WorkSession s : list) {
            LocalDate workDate = LocalDateTime.ofInstant(s.getClockIn(), zone)
                    .minusSeconds(boundary.toSecondOfDay()).toLocalDate();
            map.computeIfAbsent(s.getEmployee().getId(), k -> new HashMap<>())
                    .computeIfAbsent(workDate, k -> new ArrayList<>()).add(s);
        }
        return map;
    }

    /**
     * 時間外・休日労働の申請を、社員・日付ごとに、承認済みと申請中の合計（分）にする。
     *
     * @param list 申請
     * @return 社員の主キー → 日付 → [承認済み, 申請中]
     */
    private static Map<Long, Map<LocalDate, int[]>> groupOvertimes(List<AttendanceRequest> list) {
        Map<Long, Map<LocalDate, int[]>> map = new HashMap<>();
        for (AttendanceRequest r : list) {
            int[] sums = map.computeIfAbsent(r.getEmployee().getId(), k -> new HashMap<>())
                    .computeIfAbsent(r.getOvertimeDate(), k -> new int[2]);
            int minutes = r.getOvertimeMinutes() == null ? 0 : r.getOvertimeMinutes();
            sums[r.getStatus() == RequestStatus.APPROVED ? 0 : 1] += minutes;
        }
        return map;
    }

    /**
     * 休暇の申請を、社員ごとの、休暇がある日の集合にする（期間の外の日は除く）。
     *
     * @param list 休暇の申請
     * @param from 最初の日
     * @param to   最後の日
     * @return 社員の主キー → 休暇がある日
     */
    private static Map<Long, Set<LocalDate>> groupLeaves(Collection<AttendanceRequest> list, LocalDate from,
                                                         LocalDate to) {
        Map<Long, Set<LocalDate>> map = new HashMap<>();
        for (AttendanceRequest r : list) {
            Set<LocalDate> days = map.computeIfAbsent(r.getEmployee().getId(), k -> new HashSet<>());
            LocalDate start = r.getLeaveStart().isBefore(from) ? from : r.getLeaveStart();
            LocalDate end = r.getLeaveEnd().isAfter(to) ? to : r.getLeaveEnd();
            for (LocalDate d = start; !d.isAfter(end); d = d.plusDays(1)) {
                days.add(d);
            }
        }
        return map;
    }
}
