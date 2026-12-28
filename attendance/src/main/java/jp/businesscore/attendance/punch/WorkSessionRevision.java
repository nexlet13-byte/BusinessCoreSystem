package jp.businesscore.attendance.punch;

import jakarta.persistence.Column;
import jakarta.persistence.Entity;
import jakarta.persistence.GeneratedValue;
import jakarta.persistence.GenerationType;
import jakarta.persistence.Id;
import jakarta.persistence.Table;
import java.time.Instant;

/**
 * 勤務の記録の修正の履歴。承認された修正申請で記録を直すとき、直す前の値を残す。
 *
 * <p>打刻漏れの追加（新しい記録）では、直す前の値は null になる。
 */
@Entity
@Table(name = "work_session_revisions")
public class WorkSessionRevision {

    /** 主キー（自動採番）。 */
    @Id
    @GeneratedValue(strategy = GenerationType.IDENTITY)
    private Long id;

    /** 直した記録の主キー。 */
    @Column(name = "session_id", nullable = false)
    private Long sessionId;

    /** 直す原因になった申請の主キー（管理者が直した場合は null）。 */
    @Column(name = "request_id")
    private Long requestId;

    /** 管理者が直した場合の、直した管理者の社員の主キー（申請によるときは null）。 */
    @Column(name = "revised_by_id")
    private Long revisedById;

    /** 管理者が直した場合の理由（申請によるときは null）。 */
    @Column(name = "reason")
    private String reason;

    /** 直す前の出勤の時刻（追加なら null）。 */
    @Column(name = "before_clock_in")
    private Instant beforeClockIn;

    /** 直す前の退勤の時刻（追加なら null）。 */
    @Column(name = "before_clock_out")
    private Instant beforeClockOut;

    /** 直したあとの出勤の時刻。 */
    @Column(name = "after_clock_in", nullable = false)
    private Instant afterClockIn;

    /** 直したあとの退勤の時刻。 */
    @Column(name = "after_clock_out", nullable = false)
    private Instant afterClockOut;

    /** 直した時刻。 */
    @Column(name = "revised_at", nullable = false)
    private Instant revisedAt;

    /** JPA が使う。 */
    protected WorkSessionRevision() {
    }

    /**
     * 履歴を作る。
     *
     * @param sessionId      直した記録の主キー
     * @param requestId      申請の主キー
     * @param beforeClockIn  直す前の出勤（追加なら null）
     * @param beforeClockOut 直す前の退勤（追加なら null）
     * @param afterClockIn   直したあとの出勤
     * @param afterClockOut  直したあとの退勤
     * @param revisedAt      直した時刻
     */
    public WorkSessionRevision(Long sessionId, Long requestId, Instant beforeClockIn, Instant beforeClockOut,
                               Instant afterClockIn, Instant afterClockOut, Instant revisedAt) {
        this.sessionId = sessionId;
        this.requestId = requestId;
        this.beforeClockIn = beforeClockIn;
        this.beforeClockOut = beforeClockOut;
        this.afterClockIn = afterClockIn;
        this.afterClockOut = afterClockOut;
        this.revisedAt = revisedAt;
    }

    /**
     * 管理者が直した履歴を作る（申請によらない。退勤していない記録を終わらせるときなど）。
     *
     * @param sessionId      直した記録の主キー
     * @param adminId        直した管理者の社員の主キー
     * @param reason         理由
     * @param beforeClockIn  直す前の出勤
     * @param beforeClockOut 直す前の退勤（勤務中なら null）
     * @param afterClockIn   直したあとの出勤
     * @param afterClockOut  直したあとの退勤
     * @param revisedAt      直した時刻
     * @return 履歴
     */
    public static WorkSessionRevision byAdmin(Long sessionId, Long adminId, String reason, Instant beforeClockIn,
                                              Instant beforeClockOut, Instant afterClockIn, Instant afterClockOut,
                                              Instant revisedAt) {
        WorkSessionRevision r = new WorkSessionRevision(sessionId, null, beforeClockIn, beforeClockOut,
                afterClockIn, afterClockOut, revisedAt);
        r.revisedById = adminId;
        r.reason = reason;
        return r;
    }

    /**
     * 管理者が直した場合の、直した管理者の社員の主キーを返す。
     *
     * @return 主キー（申請によるときは null）
     */
    public Long getRevisedById() {
        return revisedById;
    }

    /**
     * 管理者が直した場合の理由を返す。
     *
     * @return 理由（申請によるときは null）
     */
    public String getReason() {
        return reason;
    }

    /**
     * 直した記録の主キーを返す。
     *
     * @return 主キー
     */
    public Long getSessionId() {
        return sessionId;
    }

    /**
     * 申請の主キーを返す。
     *
     * @return 主キー（管理者が直したときは null）
     */
    public Long getRequestId() {
        return requestId;
    }

    /**
     * 直す前の出勤の時刻を返す。
     *
     * @return 時刻（追加なら null）
     */
    public Instant getBeforeClockIn() {
        return beforeClockIn;
    }

    /**
     * 直す前の退勤の時刻を返す。
     *
     * @return 時刻（追加なら null）
     */
    public Instant getBeforeClockOut() {
        return beforeClockOut;
    }

    /**
     * 直したあとの出勤の時刻を返す。
     *
     * @return 時刻
     */
    public Instant getAfterClockIn() {
        return afterClockIn;
    }

    /**
     * 直したあとの退勤の時刻を返す。
     *
     * @return 時刻
     */
    public Instant getAfterClockOut() {
        return afterClockOut;
    }
}
