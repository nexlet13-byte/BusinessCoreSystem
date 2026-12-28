package jp.businesscore.attendance.closing;

import java.math.BigDecimal;
import java.time.LocalDate;
import java.time.YearMonth;
import java.util.HashMap;
import java.util.List;
import java.util.Map;
import jp.businesscore.attendance.common.DayType;
import jp.businesscore.attendance.employee.Employee;
import jp.businesscore.attendance.holiday.HolidayKind;
import jp.businesscore.attendance.request.AttendanceRequest;
import jp.businesscore.attendance.request.LeaveKind;
import jp.businesscore.attendance.request.RequestRepository;
import jp.businesscore.attendance.request.RequestStatus;
import jp.businesscore.attendance.request.WorkCalendar;
import jp.businesscore.attendance.workpattern.WorkPattern;
import org.springframework.stereotype.Component;

/**
 * 月を締めるとき、給与の計算に使う日数（所定労働日数・欠勤の日数・代休の日数）を、社員ごとに数える。締めの確定値として
 * 保存するので、締めたあとに勤務区分や会社の休日を変えても、給与の計算は変わらない。
 */
@Component
public class ClosingDayCounter {

    /** 申請のリポジトリ（欠勤・代休の日数を読む）。 */
    private final RequestRepository requests;

    /** 勤務日の判定。 */
    private final WorkCalendar calendar;

    /**
     * 社員の日数。
     *
     * @param scheduledDays    所定労働日数
     * @param absenceDays      承認済みの欠勤の日数（半日は 0.5）
     * @param compensatoryDays 承認済みの代休の日数（半日は 0.5。有給か無給かは、給与の計算のときの設定で決める）
     */
    public record Counts(int scheduledDays, BigDecimal absenceDays, BigDecimal compensatoryDays) {
    }

    /**
     * 作る。
     *
     * @param requests 申請のリポジトリ
     * @param calendar 勤務日の判定
     */
    public ClosingDayCounter(RequestRepository requests, WorkCalendar calendar) {
        this.requests = requests;
        this.calendar = calendar;
    }

    /**
     * 月の日数を、社員ごとにまとめて数える（社員の数で問い合わせが増えないように、会社の休日と欠勤・代休は月で1回ずつ読む）。
     *
     * @param month 月
     * @param emps  社員（勤務区分を読める状態）
     * @return 社員の主キー → 日数
     */
    public Map<Long, Counts> count(YearMonth month, List<Employee> emps) {
        Map<Long, Counts> result = new HashMap<>();
        if (emps.isEmpty()) {
            return result;
        }
        LocalDate first = month.atDay(1);
        LocalDate last = month.atEndOfMonth();
        Map<Long, Employee> employeeById = new HashMap<>();
        emps.forEach(e -> employeeById.put(e.getId(), e));
        Days days = new Days(calendar, calendar.companyHolidayKinds(first, last), first, last);
        for (AttendanceRequest r : requests.findActiveLeavesForSummary(List.copyOf(employeeById.keySet()), first, last)) {
            boolean absence = r.getLeaveKind() == LeaveKind.ABSENCE;
            boolean compensatory = r.getLeaveKind() == LeaveKind.COMPENSATORY;
            if (r.getStatus() != RequestStatus.APPROVED || !(absence || compensatory)) {
                continue;
            }
            Employee e = employeeById.get(r.getEmployee().getId());
            LocalDate from = r.getLeaveStart().isBefore(first) ? first : r.getLeaveStart();
            LocalDate to = r.getLeaveEnd().isAfter(last) ? last : r.getLeaveEnd();
            BigDecimal count = BigDecimal.valueOf(days.workDays(e, from, to)).multiply(r.getLeaveUnit().getDaysPerDay());
            days.add(e.getId(), count, compensatory);
        }
        for (Employee e : emps) {
            result.put(e.getId(), new Counts(days.scheduled(e), days.absence(e.getId()), days.compensatory(e.getId())));
        }
        return result;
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
