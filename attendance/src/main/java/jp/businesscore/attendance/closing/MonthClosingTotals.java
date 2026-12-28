package jp.businesscore.attendance.closing;

import jakarta.persistence.Column;
import jakarta.persistence.Entity;
import jakarta.persistence.Id;
import jakarta.persistence.IdClass;
import jakarta.persistence.Table;
import java.math.BigDecimal;
import java.io.Serializable;
import java.time.YearMonth;
import jp.businesscore.attendance.summary.EmployeeSummary;
import jp.businesscore.attendance.summary.LimitLevel;
import jp.businesscore.attendance.summary.MonthTotals;

/**
 * 締めた時点の、社員ごとの月の合計（確定値）。給与（J5）は、再開されていない締めのこの値を使う。
 * 社員の番号・名前も、締めた時点のものを残す。
 */
@Entity
@Table(name = "month_closing_totals")
@IdClass(MonthClosingTotals.Key.class)
public class MonthClosingTotals {

    /**
     * 複合主キー。
     *
     * @param closingId  締めの主キー
     * @param employeeId 社員の主キー
     */
    public record Key(Long closingId, Long employeeId) implements Serializable {
    }

    /** 締めの主キー。 */
    @Id
    @Column(name = "closing_id")
    private Long closingId;

    /** 社員の主キー。 */
    @Id
    @Column(name = "employee_id")
    private Long employeeId;

    /** 締めた時点の社員番号。 */
    @Column(name = "employee_no", nullable = false)
    private String employeeNo;

    /** 締めた時点の社員の名前。 */
    @Column(name = "employee_name", nullable = false)
    private String employeeName;

    /** 労働時間の合計（分）。 */
    @Column(name = "work_minutes", nullable = false)
    private int workMinutes;

    /** 所定内（分）。 */
    @Column(name = "scheduled", nullable = false)
    private int scheduled;

    /** 法定内残業（分）。 */
    @Column(name = "legal_overtime", nullable = false)
    private int legalOvertime;

    /** 時間外（分。60時間超を含む）。 */
    @Column(name = "overtime", nullable = false)
    private int overtime;

    /** 時間外のうち月60時間を超えた分（分）。 */
    @Column(name = "over60", nullable = false)
    private int over60;

    /** 週40時間超で時間外に移った、所定内の分（V18 より前に締めた月は null）。 */
    @Column(name = "shifted_scheduled")
    private Integer shiftedScheduled;

    /** 所定労働日数（V18 より前に締めた月は null）。 */
    @Column(name = "scheduled_days")
    private Integer scheduledDays;

    /** 承認済みの欠勤の日数（V18 より前に締めた月は null）。 */
    @Column(name = "absence_days")
    private BigDecimal absenceDays;

    /** 承認済みの代休の日数（V18 より前に締めた月は null）。 */
    @Column(name = "compensatory_days")
    private BigDecimal compensatoryDays;

    /** 深夜の合計（分）。 */
    @Column(name = "night", nullable = false)
    private int night;

    /** 時間外のうち深夜と重なる分（分）。 */
    @Column(name = "overtime_night", nullable = false)
    private int overtimeNight;

    /** 60時間超のうち深夜と重なる分（分）。 */
    @Column(name = "over60_night", nullable = false)
    private int over60Night;

    /** 休日労働（分）。 */
    @Column(name = "holiday", nullable = false)
    private int holiday;

    /** 休日労働のうち深夜と重なる分（分）。 */
    @Column(name = "holiday_night", nullable = false)
    private int holidayNight;

    /** 実休憩の合計（分）。 */
    @Column(name = "real_break", nullable = false)
    private int realBreak;

    /** 自動控除した休憩の合計（分）。 */
    @Column(name = "auto_deduct", nullable = false)
    private int autoDeduct;

    /** 遅刻の合計（分）。 */
    @Column(name = "late", nullable = false)
    private int late;

    /** 早退の合計（分）。 */
    @Column(name = "early", nullable = false)
    private int early;

    /** 出勤した日数。 */
    @Column(name = "worked_days", nullable = false)
    private int workedDays;

    /** 申請が足りない日数。 */
    @Column(name = "unapproved_days", nullable = false)
    private int unapprovedDays;

    /** 退勤していない記録がある日数。 */
    @Column(name = "open_days", nullable = false)
    private int openDays;

    /** 36協定の判定（{@link LimitLevel} の名前）。 */
    @Column(name = "limit_level", nullable = false)
    private String limitLevel;

    /** 36協定の判定の理由（改行区切り。なければ空）。 */
    @Column(name = "limit_messages", nullable = false)
    private String limitMessages;

    /** JPA が使う引数なしのコンストラクタ。 */
    protected MonthClosingTotals() {
    }

    /**
     * 集計から確定値を作る。
     *
     * @param closingId 締めの主キー
     * @param s         締めた時点の集計
     */
    MonthClosingTotals(Long closingId, EmployeeSummary s) {
        MonthTotals t = s.totals();
        this.closingId = closingId;
        this.employeeId = s.employeeId();
        this.employeeNo = s.employeeNo();
        this.employeeName = s.name();
        this.workMinutes = t.workMinutes();
        this.scheduled = t.scheduled();
        this.legalOvertime = t.legalOvertime();
        this.overtime = t.overtime();
        this.over60 = t.over60();
        this.night = t.night();
        this.overtimeNight = t.overtimeNight();
        this.over60Night = t.over60Night();
        this.holiday = t.holiday();
        this.holidayNight = t.holidayNight();
        this.realBreak = t.realBreak();
        this.autoDeduct = t.autoDeduct();
        this.late = t.late();
        this.early = t.early();
        this.workedDays = t.workedDays();
        this.unapprovedDays = t.unapprovedDays();
        this.openDays = t.openDays();
        this.shiftedScheduled = t.shiftedScheduled();
        this.limitLevel = s.limit().level().name();
        this.limitMessages = String.join("\n", s.limit().messages());
    }

    /**
     * 月の合計の形で返す。
     *
     * @param month 月
     * @return 合計
     */
    public MonthTotals toTotals(YearMonth month) {
        return new MonthTotals(month, workMinutes, scheduled, legalOvertime, overtime, over60, night, overtimeNight,
                over60Night, holiday, holidayNight, realBreak, autoDeduct, late, early, workedDays, unapprovedDays,
                openDays, shiftedScheduled == null ? 0 : shiftedScheduled);
    }

    /**
     * 給与の計算に使う日数（所定労働日数・欠勤・代休）を記録する。
     *
     * @param counts 日数
     */
    void recordDays(ClosingDayCounter.Counts counts) {
        this.scheduledDays = counts.scheduledDays();
        this.absenceDays = counts.absenceDays();
        this.compensatoryDays = counts.compensatoryDays();
    }

    /**
     * 給与の計算に使う値がそろっているかを返す（V18 より前に締めた月は、そろっていない）。
     *
     * @return そろっていれば true
     */
    public boolean hasPayrollBasis() {
        return shiftedScheduled != null && scheduledDays != null && absenceDays != null && compensatoryDays != null;
    }

    /**
     * 所定労働日数を返す。
     *
     * @return 日数（{@link #hasPayrollBasis()} が true のときだけ使う）
     */
    public int getScheduledDays() {
        return scheduledDays;
    }

    /**
     * 承認済みの欠勤の日数を返す。
     *
     * @return 日数（{@link #hasPayrollBasis()} が true のときだけ使う）
     */
    public BigDecimal getAbsenceDays() {
        return absenceDays;
    }

    /**
     * 承認済みの代休の日数を返す。
     *
     * @return 日数（{@link #hasPayrollBasis()} が true のときだけ使う）
     */
    public BigDecimal getCompensatoryDays() {
        return compensatoryDays;
    }

    /**
     * 週40時間超で時間外に移った、所定内の分を返す。
     *
     * @return 分（{@link #hasPayrollBasis()} が true のときだけ使う）
     */
    public int getShiftedScheduled() {
        return shiftedScheduled;
    }

    /**
     * 社員の主キーを返す。
     *
     * @return 主キー
     */
    public Long getEmployeeId() {
        return employeeId;
    }

    /**
     * 締めた時点の社員番号を返す。
     *
     * @return 社員番号
     */
    public String getEmployeeNo() {
        return employeeNo;
    }

    /**
     * 締めた時点の社員の名前を返す。
     *
     * @return 名前
     */
    public String getEmployeeName() {
        return employeeName;
    }

    /**
     * 36協定の判定を返す。
     *
     * @return 判定
     */
    public LimitLevel getLimitLevel() {
        return LimitLevel.valueOf(limitLevel);
    }

    /**
     * 36協定の判定の理由を返す。
     *
     * @return 理由（改行区切り。なければ空）
     */
    public String getLimitMessages() {
        return limitMessages;
    }
}
