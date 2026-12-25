package jp.businesscore.attendance.request;

import jakarta.persistence.Column;
import jakarta.persistence.Entity;
import jakarta.persistence.EnumType;
import jakarta.persistence.Enumerated;
import jakarta.persistence.FetchType;
import jakarta.persistence.GeneratedValue;
import jakarta.persistence.GenerationType;
import jakarta.persistence.Id;
import jakarta.persistence.JoinColumn;
import jakarta.persistence.ManyToOne;
import jakarta.persistence.Table;
import java.time.Instant;
import jp.businesscore.attendance.employee.Employee;

/** 申請の履歴の1行（誰が・いつ・何をしたか）。 */
@Entity
@Table(name = "request_events")
public class RequestEvent {

    /** 主キー（自動採番）。 */
    @Id
    @GeneratedValue(strategy = GenerationType.IDENTITY)
    private Long id;

    /** 申請の主キー。 */
    @Column(name = "request_id", nullable = false)
    private Long requestId;

    /** 段の番号（段に関係しない操作なら null）。 */
    @Column(name = "step_no")
    private Integer stepNo;

    /** 操作。 */
    @Enumerated(EnumType.STRING)
    @Column(nullable = false, length = 20)
    private EventAction action;

    /** 操作した社員（段の省略はシステムが行うので null）。 */
    @ManyToOne(fetch = FetchType.LAZY)
    @JoinColumn(name = "actor_id")
    private Employee actor;

    /** 操作した時刻。 */
    @Column(nullable = false)
    private Instant at;

    /** 操作した人の資格。 */
    @Enumerated(EnumType.STRING)
    @Column(name = "acted_as", nullable = false, length = 10)
    private ApprovalMode actedAs = ApprovalMode.SELF;

    /** 代理のとき、代わった相手の本来の承認者。 */
    @ManyToOne(fetch = FetchType.LAZY)
    @JoinColumn(name = "acted_for_id")
    private Employee actedFor;

    /** コメント。 */
    @Column(name = "event_comment", length = 200)
    private String comment;

    /** JPA が使う。 */
    protected RequestEvent() {
    }

    /**
     * 履歴を作る。
     *
     * @param requestId 申請の主キー
     * @param stepNo    段の番号（なければ null）
     * @param action    操作
     * @param actor     操作した社員（なければ null）
     * @param at        時刻
     * @param comment   コメント（なければ null）
     */
    public RequestEvent(Long requestId, Integer stepNo, EventAction action, Employee actor, Instant at,
                        String comment) {
        this.requestId = requestId;
        this.stepNo = stepNo;
        this.action = action;
        this.actor = actor;
        this.at = at;
        this.comment = comment;
    }

    /**
     * 資格つきの履歴を作る（承認・差戻し）。
     *
     * @param requestId 申請の主キー
     * @param stepNo    段の番号
     * @param action    操作
     * @param actor     操作した社員
     * @param at        時刻
     * @param comment   コメント
     * @param actedAs   操作した人の資格
     * @param actedFor  代理のとき、代わった相手（それ以外は null）
     */
    public RequestEvent(Long requestId, Integer stepNo, EventAction action, Employee actor, Instant at,
                        String comment, ApprovalMode actedAs, Employee actedFor) {
        this(requestId, stepNo, action, actor, at, comment);
        this.actedAs = actedAs;
        this.actedFor = actedAs == ApprovalMode.DELEGATE ? actedFor : null;
    }

    /**
     * 操作した人の資格を返す。
     *
     * @return 資格
     */
    public ApprovalMode getActedAs() {
        return actedAs;
    }

    /**
     * 代わった相手の本来の承認者を返す。
     *
     * @return 承認者（代理でなければ null）
     */
    public Employee getActedFor() {
        return actedFor;
    }

    /**
     * 段の番号を返す。
     *
     * @return 番号（なければ null）
     */
    public Integer getStepNo() {
        return stepNo;
    }

    /**
     * 操作を返す。
     *
     * @return 操作
     */
    public EventAction getAction() {
        return action;
    }

    /**
     * 操作した社員を返す。
     *
     * @return 社員（なければ null）
     */
    public Employee getActor() {
        return actor;
    }

    /**
     * 操作した時刻を返す。
     *
     * @return 時刻
     */
    public Instant getAt() {
        return at;
    }

    /**
     * コメントを返す。
     *
     * @return コメント（なければ null）
     */
    public String getComment() {
        return comment;
    }
}
