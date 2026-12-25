package jp.businesscore.attendance.workpattern;

import jakarta.persistence.Column;
import jakarta.persistence.Entity;
import jakarta.persistence.EnumType;
import jakarta.persistence.Enumerated;
import jakarta.persistence.GeneratedValue;
import jakarta.persistence.GenerationType;
import jakarta.persistence.Id;
import jakarta.persistence.Table;
import jakarta.persistence.Version;
import java.time.DayOfWeek;
import java.time.Duration;
import java.time.LocalTime;
import java.util.Arrays;
import java.util.EnumSet;
import java.util.Set;
import java.util.stream.Collectors;
import jp.businesscore.attendance.common.DayOption;

/**
 * 勤務区分。所定の始業・終業・休憩と、所定休日・法定休日の曜日を持ち、社員に1つ割り当てる。
 */
@Entity
@Table(name = "work_patterns")
public class WorkPattern {

    /** 既定の勤務区分の名前（マイグレーションで作る）。 */
    public static final String DEFAULT_NAME = "標準";

    /** 主キー（自動採番）。 */
    @Id
    @GeneratedValue(strategy = GenerationType.IDENTITY)
    private Long id;

    /** 名前（重複しない）。 */
    @Column(nullable = false, unique = true, length = 50)
    private String name;

    /** 所定の始業時刻。 */
    @Column(name = "start_time", nullable = false)
    private LocalTime startTime;

    /** 所定の終業時刻（始業より後）。 */
    @Column(name = "end_time", nullable = false)
    private LocalTime endTime;

    /** 所定の休憩（分）。 */
    @Column(name = "break_minutes", nullable = false)
    private int breakMinutes;

    /** 所定休日の曜日（カンマ区切りの曜日名。例 SATURDAY,SUNDAY）。 */
    @Column(name = "scheduled_off_days", nullable = false, length = 100)
    private String scheduledOffDays;

    /** 法定休日の曜日。 */
    @Enumerated(EnumType.STRING)
    @Column(name = "legal_holiday_day", nullable = false, length = 10)
    private DayOfWeek legalHolidayDay;

    /** 有効か（無効だと新しい社員には選べない）。 */
    @Column(nullable = false)
    private boolean active = true;

    /** 同時編集の検出に使う版（楽観ロック）。 */
    @Version
    private long version;

    /** JPA が使う引数なしのコンストラクタ。 */
    protected WorkPattern() {
    }

    /**
     * 勤務区分を作る（値の検査は {@link WorkPatternService} が行う）。
     *
     * @param name            名前
     * @param startTime       始業時刻
     * @param endTime         終業時刻
     * @param breakMinutes    休憩（分）
     * @param scheduledOffDays 所定休日の曜日
     * @param legalHolidayDay 法定休日の曜日
     */
    public WorkPattern(String name, LocalTime startTime, LocalTime endTime, int breakMinutes,
                       Set<DayOfWeek> scheduledOffDays, DayOfWeek legalHolidayDay) {
        apply(name, startTime, endTime, breakMinutes, scheduledOffDays, legalHolidayDay);
    }

    /**
     * 内容を書き換える。
     *
     * @param name            名前
     * @param startTime       始業時刻
     * @param endTime         終業時刻
     * @param breakMinutes    休憩（分）
     * @param scheduledOffDays 所定休日の曜日
     * @param legalHolidayDay 法定休日の曜日
     */
    public void update(String name, LocalTime startTime, LocalTime endTime, int breakMinutes,
                       Set<DayOfWeek> scheduledOffDays, DayOfWeek legalHolidayDay) {
        apply(name, startTime, endTime, breakMinutes, scheduledOffDays, legalHolidayDay);
    }

    /**
     * 内容を書き込む（コンストラクタからも呼ぶので private）。
     *
     * @param name            名前
     * @param startTime       始業時刻
     * @param endTime         終業時刻
     * @param breakMinutes    休憩（分）
     * @param scheduledOffDays 所定休日の曜日
     * @param legalHolidayDay 法定休日の曜日
     */
    private void apply(String name, LocalTime startTime, LocalTime endTime, int breakMinutes,
                       Set<DayOfWeek> scheduledOffDays, DayOfWeek legalHolidayDay) {
        this.name = name;
        this.startTime = startTime;
        this.endTime = endTime;
        this.breakMinutes = breakMinutes;
        this.scheduledOffDays = scheduledOffDays.stream().sorted().map(DayOfWeek::name)
                .collect(Collectors.joining(","));
        this.legalHolidayDay = legalHolidayDay;
    }

    /**
     * 所定労働時間（終業−始業−休憩）を返す。
     *
     * @return 所定労働時間
     */
    public Duration scheduledWorkDuration() {
        return Duration.between(startTime, endTime).minusMinutes(breakMinutes);
    }

    /**
     * 主キーを返す。
     *
     * @return 主キー
     */
    public Long getId() {
        return id;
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
     * 始業時刻を返す。
     *
     * @return 始業時刻
     */
    public LocalTime getStartTime() {
        return startTime;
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
     * 休憩（分）を返す。
     *
     * @return 休憩（分）
     */
    public int getBreakMinutes() {
        return breakMinutes;
    }

    /**
     * 所定休日の曜日を返す。
     *
     * @return 所定休日の曜日（なければ空）
     */
    public Set<DayOfWeek> getScheduledOffDays() {
        if (scheduledOffDays == null || scheduledOffDays.isBlank()) {
            return EnumSet.noneOf(DayOfWeek.class);
        }
        return Arrays.stream(scheduledOffDays.split(",")).map(DayOfWeek::valueOf)
                .collect(Collectors.toCollection(() -> EnumSet.noneOf(DayOfWeek.class)));
    }

    /**
     * 所定休日の曜日を、日本語で並べた文字列にして返す（一覧の表示用）。
     *
     * @return 例「土曜日、日曜日」（なければ「なし」）
     */
    public String getScheduledOffDaysLabel() {
        Set<DayOfWeek> days = getScheduledOffDays();
        return days.isEmpty() ? "なし" : days.stream().map(DayOption::labelOf).collect(Collectors.joining("、"));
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
     * 法定休日の曜日の日本語の名前を返す（表示用）。
     *
     * @return 日本語の名前
     */
    public String getLegalHolidayDayLabel() {
        return DayOption.labelOf(legalHolidayDay);
    }

    /**
     * 有効かを返す。
     *
     * @return 有効なら true
     */
    public boolean isActive() {
        return active;
    }

    /**
     * 有効・無効を切り替える。
     *
     * @param active 有効にするなら true
     */
    public void setActive(boolean active) {
        this.active = active;
    }

    /**
     * 版を返す。
     *
     * @return 版
     */
    public long getVersion() {
        return version;
    }
}
