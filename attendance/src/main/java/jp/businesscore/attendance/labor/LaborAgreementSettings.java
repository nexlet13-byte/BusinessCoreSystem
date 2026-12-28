package jp.businesscore.attendance.labor;

import jakarta.persistence.Column;
import jakarta.persistence.Entity;
import jakarta.persistence.FetchType;
import jakarta.persistence.Id;
import jakarta.persistence.JoinColumn;
import jakarta.persistence.ManyToOne;
import jakarta.persistence.Table;
import jakarta.persistence.Version;
import java.time.Instant;
import java.time.LocalTime;
import jp.businesscore.attendance.employee.Employee;

/** 36協定の設定（会社に1つ。1行だけ持ち、主キーは常に 1）。 */
@Entity
@Table(name = "labor_agreement_settings")
public class LaborAgreementSettings {

    /** 1行だけの主キー。 */
    public static final short ID = 1;

    /** 主キー（常に 1）。 */
    @Id
    private Short id;

    /** 特別条項があるか。 */
    @Column(name = "has_special_clause", nullable = false)
    private boolean hasSpecialClause;

    /** 36協定の対象期間（1年）の最初の月（1〜12）。 */
    @Column(name = "year_start_month", nullable = false)
    private short yearStartMonth;

    /** 日付の境界（勤務日を決める時刻。出勤の時刻からこれを引いた日付が勤務日）。 */
    @Column(name = "day_boundary", nullable = false)
    private LocalTime dayBoundary;

    /** 代休を取れる期限（休日労働の日から何か月以内か。0 は期限なし）。 */
    @Column(name = "compensatory_deadline_months", nullable = false)
    private short compensatoryDeadlineMonths;

    /** 最後に変更した日時。 */
    @Column(name = "updated_at", nullable = false)
    private Instant updatedAt;

    /** 最後に変更した管理者（初期の行は null）。 */
    @ManyToOne(fetch = FetchType.LAZY)
    @JoinColumn(name = "updated_by_id")
    private Employee updatedBy;

    /** 同時編集の検出に使う版（楽観ロック）。 */
    @Version
    private long version;

    /** JPA が使う引数なしのコンストラクタ。 */
    protected LaborAgreementSettings() {
    }

    /**
     * 設定を書き換える（値の検査は {@link LaborAgreementService} が行う）。
     *
     * @param hasSpecialClause 特別条項があるか
     * @param yearStartMonth   年の起算月
     * @param dayBoundary      日付の境界
     * @param deadlineMonths   代休を取れる期限（か月。0 は期限なし）
     * @param by               変更した管理者
     * @param at               変更した日時
     */
    void update(boolean hasSpecialClause, int yearStartMonth, LocalTime dayBoundary, int deadlineMonths, Employee by,
                Instant at) {
        this.hasSpecialClause = hasSpecialClause;
        this.yearStartMonth = (short) yearStartMonth;
        this.dayBoundary = dayBoundary;
        this.compensatoryDeadlineMonths = (short) deadlineMonths;
        this.updatedBy = by;
        this.updatedAt = at;
    }

    /**
     * 特別条項があるかを返す。
     *
     * @return あれば true
     */
    public boolean isHasSpecialClause() {
        return hasSpecialClause;
    }

    /**
     * 年の起算月を返す。
     *
     * @return 1〜12
     */
    public int getYearStartMonth() {
        return yearStartMonth;
    }

    /**
     * 日付の境界を返す。
     *
     * @return 時刻（0:00〜12:00）
     */
    public LocalTime getDayBoundary() {
        return dayBoundary;
    }

    /**
     * 代休を取れる期限を返す。
     *
     * @return 休日労働の日から何か月以内か（0 は期限なし）
     */
    public int getCompensatoryDeadlineMonths() {
        return compensatoryDeadlineMonths;
    }

    /**
     * 最後に変更した日時を返す。
     *
     * @return 日時
     */
    public Instant getUpdatedAt() {
        return updatedAt;
    }

    /**
     * 最後に変更した管理者を返す。
     *
     * @return 管理者（初期の行は null）
     */
    public Employee getUpdatedBy() {
        return updatedBy;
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
