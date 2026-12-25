package jp.businesscore.attendance.master;

import java.time.DayOfWeek;
import java.time.LocalTime;
import java.util.HashSet;
import java.util.Set;
import jp.businesscore.attendance.workpattern.WorkPattern;
import org.springframework.format.annotation.DateTimeFormat;

/** 勤務区分の登録・編集の画面の入力。値の検査は {@code WorkPatternService} が行う。 */
public class WorkPatternForm {

    /** 名前。 */
    private String name;

    /** 始業時刻。 */
    @DateTimeFormat(pattern = "HH:mm")
    private LocalTime startTime = LocalTime.of(9, 0);

    /** 終業時刻。 */
    @DateTimeFormat(pattern = "HH:mm")
    private LocalTime endTime = LocalTime.of(18, 0);

    /** 休憩（分）。 */
    private int breakMinutes = 60;

    /** 所定休日の曜日。 */
    private Set<DayOfWeek> scheduledOffDays = new HashSet<>(Set.of(DayOfWeek.SATURDAY, DayOfWeek.SUNDAY));

    /** 法定休日の曜日。 */
    private DayOfWeek legalHolidayDay = DayOfWeek.SUNDAY;

    /** 画面を開いたときの版（編集のとき、同時編集の検出に使う）。 */
    private long version;

    /**
     * 勤務区分の内容を入れた入力を作る（編集画面の初期表示用）。
     *
     * @param p 勤務区分
     * @return 入力
     */
    public static WorkPatternForm from(WorkPattern p) {
        WorkPatternForm f = new WorkPatternForm();
        f.name = p.getName();
        f.startTime = p.getStartTime();
        f.endTime = p.getEndTime();
        f.breakMinutes = p.getBreakMinutes();
        f.scheduledOffDays = new HashSet<>(p.getScheduledOffDays());
        f.legalHolidayDay = p.getLegalHolidayDay();
        f.version = p.getVersion();
        return f;
    }

    /**
     * 名前を返す。
     *
     * @return 名前
     */
    public String getName() {
        return name;
    }

    /**
     * 名前を設定する。
     *
     * @param name 名前
     */
    public void setName(String name) {
        this.name = name;
    }

    /**
     * 始業時刻を返す。
     *
     * @return 始業時刻
     */
    public LocalTime getStartTime() {
        return startTime;
    }

    /**
     * 始業時刻を設定する。
     *
     * @param startTime 始業時刻
     */
    public void setStartTime(LocalTime startTime) {
        this.startTime = startTime;
    }

    /**
     * 終業時刻を返す。
     *
     * @return 終業時刻
     */
    public LocalTime getEndTime() {
        return endTime;
    }

    /**
     * 終業時刻を設定する。
     *
     * @param endTime 終業時刻
     */
    public void setEndTime(LocalTime endTime) {
        this.endTime = endTime;
    }

    /**
     * 休憩（分）を返す。
     *
     * @return 休憩（分）
     */
    public int getBreakMinutes() {
        return breakMinutes;
    }

    /**
     * 休憩（分）を設定する。
     *
     * @param breakMinutes 休憩（分）
     */
    public void setBreakMinutes(int breakMinutes) {
        this.breakMinutes = breakMinutes;
    }

    /**
     * 所定休日の曜日を返す。
     *
     * @return 所定休日の曜日
     */
    public Set<DayOfWeek> getScheduledOffDays() {
        return scheduledOffDays;
    }

    /**
     * 所定休日の曜日を設定する。
     *
     * @param scheduledOffDays 所定休日の曜日
     */
    public void setScheduledOffDays(Set<DayOfWeek> scheduledOffDays) {
        this.scheduledOffDays = scheduledOffDays;
    }

    /**
     * 法定休日の曜日を返す。
     *
     * @return 法定休日の曜日
     */
    public DayOfWeek getLegalHolidayDay() {
        return legalHolidayDay;
    }

    /**
     * 法定休日の曜日を設定する。
     *
     * @param legalHolidayDay 法定休日の曜日
     */
    public void setLegalHolidayDay(DayOfWeek legalHolidayDay) {
        this.legalHolidayDay = legalHolidayDay;
    }

    /**
     * 版を返す。
     *
     * @return 版
     */
    public long getVersion() {
        return version;
    }

    /**
     * 版を設定する。
     *
     * @param version 版
     */
    public void setVersion(long version) {
        this.version = version;
    }
}
