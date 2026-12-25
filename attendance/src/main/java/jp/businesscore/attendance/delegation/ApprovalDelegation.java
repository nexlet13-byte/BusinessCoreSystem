package jp.businesscore.attendance.delegation;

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

/** 代理人の登録（期間つき）。期間は日本時間の日付で、両端を含む。 */
@Entity
@Table(name = "approval_delegations")
public class ApprovalDelegation {

    /** 主キー。 */
    @Id
    @GeneratedValue(strategy = GenerationType.IDENTITY)
    private Long id;

    /** 代わってもらう人（承認者）。 */
    @ManyToOne(fetch = FetchType.LAZY, optional = false)
    @JoinColumn(name = "delegator_id", nullable = false)
    private Employee delegator;

    /** 代理人。 */
    @ManyToOne(fetch = FetchType.LAZY, optional = false)
    @JoinColumn(name = "delegate_id", nullable = false)
    private Employee delegate;

    /** 期間の最初の日。 */
    @Column(name = "start_date", nullable = false)
    private LocalDate startDate;

    /** 期間の最後の日（この日を含む）。 */
    @Column(name = "end_date", nullable = false)
    private LocalDate endDate;

    /** 登録した人（本人または管理者）。 */
    @ManyToOne(fetch = FetchType.LAZY, optional = false)
    @JoinColumn(name = "created_by", nullable = false)
    private Employee createdBy;

    /** 登録した日時。 */
    @Column(name = "created_at", nullable = false)
    private Instant createdAt;

    /** 取り消した日時（取り消されていなければ null）。 */
    @Column(name = "revoked_at")
    private Instant revokedAt;

    /** 楽観ロックの版。 */
    @Version
    private long version;

    /** JPA 用。 */
    protected ApprovalDelegation() {
    }

    /**
     * 代理人の登録を作る。
     *
     * @param delegator 代わってもらう人
     * @param delegate  代理人
     * @param startDate 期間の最初の日
     * @param endDate   期間の最後の日
     * @param createdBy 登録した人
     * @param createdAt 登録した日時
     */
    public ApprovalDelegation(Employee delegator, Employee delegate, LocalDate startDate, LocalDate endDate,
                              Employee createdBy, Instant createdAt) {
        this.delegator = delegator;
        this.delegate = delegate;
        this.startDate = startDate;
        this.endDate = endDate;
        this.createdBy = createdBy;
        this.createdAt = createdAt;
    }

    /**
     * 取り消す。
     *
     * @param at 取り消した日時
     */
    void revoke(Instant at) {
        this.revokedAt = at;
    }

    /**
     * 指定の日に、代理として働くかを返す（取り消されておらず、期間に入っている）。
     *
     * @param day 日付
     * @return 働くなら true
     */
    public boolean isEffectiveOn(LocalDate day) {
        return revokedAt == null && !day.isBefore(startDate) && !day.isAfter(endDate);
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
     * 代わってもらう人を返す。
     *
     * @return 承認者
     */
    public Employee getDelegator() {
        return delegator;
    }

    /**
     * 代理人を返す。
     *
     * @return 代理人
     */
    public Employee getDelegate() {
        return delegate;
    }

    /**
     * 期間の最初の日を返す。
     *
     * @return 日付
     */
    public LocalDate getStartDate() {
        return startDate;
    }

    /**
     * 期間の最後の日を返す。
     *
     * @return 日付
     */
    public LocalDate getEndDate() {
        return endDate;
    }

    /**
     * 登録した人を返す。
     *
     * @return 社員
     */
    public Employee getCreatedBy() {
        return createdBy;
    }

    /**
     * 取り消した日時を返す。
     *
     * @return 日時（取り消されていなければ null）
     */
    public Instant getRevokedAt() {
        return revokedAt;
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
