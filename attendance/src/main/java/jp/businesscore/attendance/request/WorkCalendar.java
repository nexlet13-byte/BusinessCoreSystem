package jp.businesscore.attendance.request;

import java.time.DayOfWeek;
import java.time.LocalDate;
import java.util.HashSet;
import java.util.Map;
import java.util.Set;
import java.util.TreeMap;
import jp.businesscore.attendance.employee.Employee;
import jp.businesscore.attendance.holiday.CompanyHoliday;
import jp.businesscore.attendance.holiday.CompanyHolidayRepository;
import jp.businesscore.attendance.holiday.HolidayKind;
import jp.businesscore.attendance.summary.DayType;
import jp.businesscore.attendance.workpattern.WorkPattern;
import org.springframework.stereotype.Component;

/**
 * 社員の勤務日の判定（休暇と時間外・休日労働で共通）。勤務区分の所定休日・法定休日の曜日と、
 * 会社の休日を除いた日が勤務日で、それ以外の日が休日。
 */
@Component
public class WorkCalendar {

    /** 会社の休日のリポジトリ。 */
    private final CompanyHolidayRepository holidays;

    /**
     * 部品を作る。
     *
     * @param holidays 会社の休日のリポジトリ
     */
    public WorkCalendar(CompanyHolidayRepository holidays) {
        this.holidays = holidays;
    }

    /**
     * 期間のうち、社員の勤務日（所定休日・法定休日の曜日と、会社の休日を除いた日）を返す。
     *
     * @param employee 社員（勤務区分を持つ）
     * @param start    最初の日
     * @param end      最後の日
     * @return 勤務日の集合
     */
    public Set<LocalDate> workDays(Employee employee, LocalDate start, LocalDate end) {
        WorkPattern pattern = employee.getWorkPattern();
        Set<DayOfWeek> off = new HashSet<>(pattern.getScheduledOffDays());
        if (pattern.getLegalHolidayDay() != null) {
            off.add(pattern.getLegalHolidayDay());
        }
        Set<LocalDate> companyHolidays = new HashSet<>();
        for (CompanyHoliday h : holidays.findByHolidayDateBetweenOrderByHolidayDate(start, end)) {
            companyHolidays.add(h.getHolidayDate());
        }
        Set<LocalDate> result = new HashSet<>();
        for (LocalDate d = start; !d.isAfter(end); d = d.plusDays(1)) {
            if (!off.contains(d.getDayOfWeek()) && !companyHolidays.contains(d)) {
                result.add(d);
            }
        }
        return result;
    }

    /**
     * その日が、社員の勤務日かを返す。
     *
     * @param employee 社員
     * @param day      日付
     * @return 勤務日なら true、休日なら false
     */
    public boolean isWorkDay(Employee employee, LocalDate day) {
        return !workDays(employee, day, day).isEmpty();
    }

    /**
     * 期間の各日の種類（勤務日・所定休日・法定休日）を返す。法定休日は、勤務区分の法定休日の曜日、または
     * 会社の休日で種類が「法定休日」の日。法定休日が、所定休日より優先する。
     *
     * @param employee 社員（勤務区分を持つ）
     * @param start    最初の日
     * @param end      最後の日
     * @return 日付ごとの種類（日付の順）
     */
    public Map<LocalDate, DayType> dayTypes(Employee employee, LocalDate start, LocalDate end) {
        return dayTypes(employee.getWorkPattern(), companyHolidayKinds(start, end), start, end);
    }

    /**
     * 期間の会社の休日を、種類と一緒に読む（多くの社員の日の種類を出すとき、1回だけ読んで使い回す）。
     *
     * @param start 最初の日
     * @param end   最後の日
     * @return 日付ごとの休日の種類
     */
    public Map<LocalDate, HolidayKind> companyHolidayKinds(LocalDate start, LocalDate end) {
        Map<LocalDate, HolidayKind> result = new TreeMap<>();
        for (CompanyHoliday h : holidays.findByHolidayDateBetweenOrderByHolidayDate(start, end)) {
            result.put(h.getHolidayDate(), h.getKind());
        }
        return result;
    }

    /**
     * 期間の各日の種類を、読んでおいた会社の休日から求める（DB は読まない）。
     *
     * @param pattern         勤務区分
     * @param companyHolidays 日付ごとの会社の休日の種類
     * @param start           最初の日
     * @param end             最後の日
     * @return 日付ごとの種類（日付の順）
     */
    public Map<LocalDate, DayType> dayTypes(WorkPattern pattern, Map<LocalDate, HolidayKind> companyHolidays,
                                            LocalDate start, LocalDate end) {
        Set<DayOfWeek> scheduledOff = pattern.getScheduledOffDays();
        Map<LocalDate, DayType> result = new TreeMap<>();
        for (LocalDate d = start; !d.isAfter(end); d = d.plusDays(1)) {
            HolidayKind company = companyHolidays.get(d);
            if (d.getDayOfWeek() == pattern.getLegalHolidayDay() || company == HolidayKind.LEGAL) {
                result.put(d, DayType.LEGAL_HOLIDAY);
            } else if (scheduledOff.contains(d.getDayOfWeek()) || company == HolidayKind.SCHEDULED) {
                result.put(d, DayType.SCHEDULED_OFF);
            } else {
                result.put(d, DayType.WORK);
            }
        }
        return result;
    }
}
