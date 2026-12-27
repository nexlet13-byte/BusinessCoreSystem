package jp.businesscore.attendance.punch;

import jakarta.persistence.Column;
import jakarta.persistence.Entity;
import jakarta.persistence.FetchType;
import jakarta.persistence.GeneratedValue;
import jakarta.persistence.GenerationType;
import jakarta.persistence.Id;
import jakarta.persistence.JoinColumn;
import jakarta.persistence.ManyToOne;
import jakarta.persistence.Table;
import jakarta.persistence.Version;
import java.time.Instant;
import java.time.LocalDate;
import jp.businesscore.attendance.employee.Employee;

/**
 * 勤務の記録（出勤から退勤までの1組）。退勤していなければ「勤務中」。
 *
 * <p>時刻は {@link Instant}（絶対的な時刻）で持ち、勤務の日付は出勤した日（日本時間）にする。
 */
@Entity
@Table(name = "work_sessions")
public class WorkSession {

    /** 主キー（自動採番）。 */
    @Id
    @GeneratedValue(strategy = GenerationType.IDENTITY)
    private Long id;

    /** 勤務した社員。 */
    @ManyToOne(fetch = FetchType.LAZY, optional = false)
    @JoinColumn(name = "employee_id", nullable = false)
    private Employee employee;

    /** 出勤した日（日本時間）。 */
    @Column(name = "work_date", nullable = false)
    private LocalDate workDate;

    /** 出勤の時刻。 */
    @Column(name = "clock_in", nullable = false)
    private Instant clockIn;

    /** 退勤の時刻。勤務中なら null。 */
    @Column(name = "clock_out")
    private Instant clockOut;

    /** 楽観ロックの版。 */
    @Version
    private long version;

    /** JPA が使う。 */
    protected WorkSession() {
    }

    /**
     * 出勤の記録を作る（勤務中）。
     *
     * @param employee 社員
     * @param workDate 出勤した日（日本時間）
     * @param clockIn  出勤の時刻
     */
    public WorkSession(Employee employee, LocalDate workDate, Instant clockIn) {
        this.employee = employee;
        this.workDate = workDate;
        this.clockIn = clockIn;
    }

    /**
     * 退勤を記録する。
     *
     * @param at 退勤の時刻（出勤より後であること）
     * @throws IllegalArgumentException 出勤以前の時刻のとき
     * @throws IllegalStateException    すでに退勤しているとき
     */
    public void clockOut(Instant at) {
        if (clockOut != null) {
            throw new IllegalStateException("すでに退勤しています");
        }
        if (!at.isAfter(clockIn)) {
            throw new IllegalArgumentException("退勤は出勤より後の時刻にしてください");
        }
        this.clockOut = at;
    }

    /**
     * 出勤・退勤の時刻を直す（承認された修正申請で使う）。勤務日も出勤時刻から付け直す。
     *
     * @param newWorkDate 出勤した日（日本時間）
     * @param newIn       出勤の時刻
     * @param newOut      退勤の時刻（出勤より後であること）
     * @throws IllegalArgumentException 退勤が出勤以前のとき
     */
    public void correct(LocalDate newWorkDate, Instant newIn, Instant newOut) {
        if (!newOut.isAfter(newIn)) {
            throw new IllegalArgumentException("退勤は出勤より後の時刻にしてください");
        }
        this.workDate = newWorkDate;
        this.clockIn = newIn;
        this.clockOut = newOut;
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
     * 出勤した日を返す。
     *
     * @return 出勤した日（日本時間）
     */
    public LocalDate getWorkDate() {
        return workDate;
    }

    /**
     * 出勤の時刻を返す。
     *
     * @return 出勤の時刻
     */
    public Instant getClockIn() {
        return clockIn;
    }

    /**
     * 退勤の時刻を返す。
     *
     * @return 退勤の時刻（勤務中なら null）
     */
    public Instant getClockOut() {
        return clockOut;
    }

    /**
     * 社員を返す（月次の集計で、記録を社員ごとに分けるのに使う）。
     *
     * @return 社員
     */
    public jp.businesscore.attendance.employee.Employee getEmployee() {
        return employee;
    }
}
