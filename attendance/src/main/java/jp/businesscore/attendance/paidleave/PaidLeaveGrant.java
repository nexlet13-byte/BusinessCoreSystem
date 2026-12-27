package jp.businesscore.attendance.paidleave;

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
import jakarta.persistence.Version;
import java.math.BigDecimal;
import java.time.Instant;
import java.time.LocalDate;
import jp.businesscore.attendance.employee.Employee;

/**
 * 年次有給休暇の付与の記録（年次有給休暇管理簿の「基準日・日数」）。削除はせず、取り消すときは取消の印を付ける。
 */
@Entity
@Table(name = "paid_leave_grants")
public class PaidLeaveGrant {

    /** 主キー（自動採番）。 */
    @Id
    @GeneratedValue(strategy = GenerationType.IDENTITY)
    private Long id;

    /** 付与された社員。 */
    @ManyToOne(fetch = FetchType.LAZY, optional = false)
    @JoinColumn(name = "employee_id", nullable = false)
    private Employee employee;

    /** 基準日（付与した日）。 */
    @Column(name = "granted_on", nullable = false)
    private LocalDate grantedOn;

    /** 付与した日数（0.5日単位）。 */
    @Column(nullable = false, precision = 4, scale = 1)
    private BigDecimal days;

    /** 付与のしかた。 */
    @Enumerated(EnumType.STRING)
    @Column(nullable = false, length = 10)
    private PaidLeaveGrantKind kind;

    /** 法定の付与のときの、継続勤務の月数（6、18、30、…）。手動の付与では null。 */
    @Column(name = "service_months")
    private Integer serviceMonths;

    /** 理由・メモ。 */
    @Column(length = 200)
    private String note;

    /** 付与を実行した管理者。 */
    @ManyToOne(fetch = FetchType.LAZY, optional = false)
    @JoinColumn(name = "created_by_id", nullable = false)
    private Employee createdBy;

    /** 付与を実行した日時。 */
    @Column(name = "created_at", nullable = false)
    private Instant createdAt;

    /** 取り消した日時（取り消されていなければ null）。 */
    @Column(name = "revoked_at")
    private Instant revokedAt;

    /** 取り消した管理者（取り消されていなければ null）。 */
    @ManyToOne(fetch = FetchType.LAZY)
    @JoinColumn(name = "revoked_by_id")
    private Employee revokedBy;

    /** 同時編集の検出に使う版（楽観ロック）。 */
    @Version
    private long version;

    /** JPA が使う引数なしのコンストラクタ。 */
    protected PaidLeaveGrant() {
    }

    /**
     * 付与を作る（呼び出しは {@link #auto} と {@link #manual} から）。
     *
     * @param employee 付与される社員
     * @param grantedOn 基準日
     * @param days 日数
     * @param kind 付与のしかた
     * @param serviceMonths 継続勤務の月数（手動なら null）
     * @param note 理由・メモ
     * @param createdBy 実行した管理者
     * @param createdAt 実行した日時
     */
    private PaidLeaveGrant(Employee employee, LocalDate grantedOn, BigDecimal days, PaidLeaveGrantKind kind,
                           Integer serviceMonths, String note, Employee createdBy, Instant createdAt) {
        this.employee = employee;
        this.grantedOn = grantedOn;
        this.days = days;
        this.kind = kind;
        this.serviceMonths = serviceMonths;
        this.note = note;
        this.createdBy = createdBy;
        this.createdAt = createdAt;
    }

    /**
     * 法定の表から計算した日数の付与を作る。
     *
     * @param employee      付与される社員
     * @param grantedOn     基準日
     * @param days          日数
     * @param serviceMonths 継続勤務の月数
     * @param createdBy     実行した管理者
     * @param createdAt     実行した日時
     * @return 付与
     */
    static PaidLeaveGrant auto(Employee employee, LocalDate grantedOn, BigDecimal days, int serviceMonths,
                               Employee createdBy, Instant createdAt) {
        return new PaidLeaveGrant(employee, grantedOn, days, PaidLeaveGrantKind.AUTO, serviceMonths, null, createdBy,
                createdAt);
    }

    /**
     * 日付と日数を指定した付与を作る。
     *
     * @param employee  付与される社員
     * @param grantedOn 基準日
     * @param days      日数
     * @param note      理由
     * @param createdBy 実行した管理者
     * @param createdAt 実行した日時
     * @return 付与
     */
    static PaidLeaveGrant manual(Employee employee, LocalDate grantedOn, BigDecimal days, String note,
                                 Employee createdBy, Instant createdAt) {
        return new PaidLeaveGrant(employee, grantedOn, days, PaidLeaveGrantKind.MANUAL, null, note, createdBy,
                createdAt);
    }

    /**
     * 付与を取り消す。
     *
     * @param by 取り消す管理者
     * @param at 取り消す日時
     */
    void revoke(Employee by, Instant at) {
        this.revokedBy = by;
        this.revokedAt = at;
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
     * 付与された社員を返す。
     *
     * @return 社員
     */
    public Employee getEmployee() {
        return employee;
    }

    /**
     * 基準日を返す。
     *
     * @return 基準日
     */
    public LocalDate getGrantedOn() {
        return grantedOn;
    }

    /**
     * 時効で消滅する日（基準日の2年後）を返す。この日の前日まで使える。
     *
     * @return 消滅する日
     */
    public LocalDate getExpiresOn() {
        return PaidLeaveRules.expiresOn(grantedOn);
    }

    /**
     * 付与した日数を返す。
     *
     * @return 日数
     */
    public BigDecimal getDays() {
        return days;
    }

    /**
     * 付与のしかたを返す。
     *
     * @return 付与のしかた
     */
    public PaidLeaveGrantKind getKind() {
        return kind;
    }

    /**
     * 継続勤務の月数を返す。
     *
     * @return 月数（手動の付与なら null）
     */
    public Integer getServiceMonths() {
        return serviceMonths;
    }

    /**
     * 理由・メモを返す。
     *
     * @return 理由・メモ（なければ null）
     */
    public String getNote() {
        return note;
    }

    /**
     * 付与を実行した管理者を返す。
     *
     * @return 管理者
     */
    public Employee getCreatedBy() {
        return createdBy;
    }

    /**
     * 付与を実行した日時を返す。
     *
     * @return 日時
     */
    public Instant getCreatedAt() {
        return createdAt;
    }

    /**
     * 取り消された日時を返す。
     *
     * @return 日時（取り消されていなければ null）
     */
    public Instant getRevokedAt() {
        return revokedAt;
    }

    /**
     * 取り消されたかを返す。
     *
     * @return 取り消されていれば true
     */
    public boolean isRevoked() {
        return revokedAt != null;
    }

    /**
     * 取り消した管理者を返す。
     *
     * @return 管理者（取り消されていなければ null）
     */
    public Employee getRevokedBy() {
        return revokedBy;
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
