package jp.businesscore.attendance.payroll;

import jakarta.persistence.Column;
import jakarta.persistence.Entity;
import jakarta.persistence.EnumType;
import jakarta.persistence.Enumerated;
import jakarta.persistence.GeneratedValue;
import jakarta.persistence.GenerationType;
import jakarta.persistence.Id;
import jakarta.persistence.Table;
import jakarta.persistence.Version;
import java.time.Instant;
import java.time.LocalDate;

/** 給与計算の1回（締めた月に対して。下書きは計算し直せ、確定したものは変えない）。 */
@Entity
@Table(name = "payroll_runs")
public class PayrollRun {

    /** 主キー。 */
    @Id
    @GeneratedValue(strategy = GenerationType.IDENTITY)
    @Column(name = "id", nullable = false)
    private Long id;

    /** 対象の締め（月の締め）の主キー。 */
    @Column(name = "closing_id", nullable = false)
    private Long closingId;

    /** 対象の月（その月の1日）。 */
    @Column(name = "month", nullable = false)
    private LocalDate month;

    /** 状態。 */
    @Enumerated(EnumType.STRING)
    @Column(name = "status", nullable = false)
    private PayrollStatus status;

    /** 計算した日時。 */
    @Column(name = "calculated_at", nullable = false)
    private Instant calculatedAt;

    /** 計算した管理者の主キー。 */
    @Column(name = "calculated_by_id", nullable = false)
    private Long calculatedById;

    /** 確定した日時（下書きは null）。 */
    @Column(name = "confirmed_at")
    private Instant confirmedAt;

    /** 確定した管理者の主キー（下書きは null）。 */
    @Column(name = "confirmed_by_id")
    private Long confirmedById;

    /** 支給日（確定のときに入力。下書きは null）。 */
    @Column(name = "payment_date")
    private LocalDate paymentDate;

    /** 同時の更新の検出に使う版（楽観ロック）。 */
    @Version
    @Column(name = "version", nullable = false)
    private long version;

    /** JPA が使う引数なしのコンストラクタ。 */
    protected PayrollRun() {
    }

    /**
     * 下書きの計算を作る。
     *
     * @param closingId 締めの主キー
     * @param month     対象の月
     * @param by        計算した管理者の主キー
     * @param at        計算した日時
     */
    PayrollRun(Long closingId, LocalDate month, Long by, Instant at) {
        this.closingId = closingId;
        this.month = month;
        this.status = PayrollStatus.DRAFT;
        this.calculatedById = by;
        this.calculatedAt = at;
    }

    /**
     * 確定する。
     *
     * @param paymentDate 支給日
     * @param by          確定した管理者の主キー
     * @param at          確定した日時
     * @throws IllegalStateException 下書きでないとき
     */
    void confirm(LocalDate paymentDate, Long by, Instant at) {
        if (status != PayrollStatus.DRAFT) {
            throw new IllegalStateException("下書きではありません: " + id);
        }
        this.status = PayrollStatus.CONFIRMED;
        this.paymentDate = paymentDate;
        this.confirmedById = by;
        this.confirmedAt = at;
    }

    /**
     * 確定済みかを返す。
     *
     * @return 確定済みなら true
     */
    public boolean isConfirmed() {
        return status == PayrollStatus.CONFIRMED;
    }

    /**
     * 主キー を返す。
     *
     * @return 値
     */
    public Long getId() {
        return id;
    }

    /**
     * 対象の締め（月の締め）の主キー を返す。
     *
     * @return 値
     */
    public Long getClosingId() {
        return closingId;
    }

    /**
     * 対象の月（その月の1日） を返す。
     *
     * @return 値
     */
    public LocalDate getMonth() {
        return month;
    }

    /**
     * 状態 を返す。
     *
     * @return 値
     */
    public PayrollStatus getStatus() {
        return status;
    }

    /**
     * 計算した日時 を返す。
     *
     * @return 値
     */
    public Instant getCalculatedAt() {
        return calculatedAt;
    }

    /**
     * 計算した管理者の主キー を返す。
     *
     * @return 値
     */
    public Long getCalculatedById() {
        return calculatedById;
    }

    /**
     * 確定した日時（下書きは null） を返す。
     *
     * @return 値
     */
    public Instant getConfirmedAt() {
        return confirmedAt;
    }

    /**
     * 確定した管理者の主キー（下書きは null） を返す。
     *
     * @return 値
     */
    public Long getConfirmedById() {
        return confirmedById;
    }

    /**
     * 支給日（確定のときに入力。下書きは null） を返す。
     *
     * @return 値
     */
    public LocalDate getPaymentDate() {
        return paymentDate;
    }

    /**
     * 同時の更新の検出に使う版（楽観ロック） を返す。
     *
     * @return 値
     */
    public long getVersion() {
        return version;
    }
}
