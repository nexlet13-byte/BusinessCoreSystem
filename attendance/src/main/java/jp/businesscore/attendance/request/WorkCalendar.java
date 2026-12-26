package jp.businesscore.attendance.request;

import java.time.DayOfWeek;
import java.time.LocalDate;
import java.util.HashSet;
import java.util.Set;
import jp.businesscore.attendance.employee.Employee;
import jp.businesscore.attendance.holiday.CompanyHoliday;
import jp.businesscore.attendance.holiday.CompanyHolidayRepository;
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
}
