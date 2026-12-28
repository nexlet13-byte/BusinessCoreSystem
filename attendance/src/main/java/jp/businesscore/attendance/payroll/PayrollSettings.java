package jp.businesscore.attendance.payroll;

import jakarta.persistence.Column;
import jakarta.persistence.Entity;
import jakarta.persistence.Id;
import jakarta.persistence.Table;
import jakarta.persistence.Version;
import java.math.BigDecimal;
import java.time.Instant;

/** 給与の設定（会社に1つ。1行だけ持ち、主キーは常に 1）。 */
@Entity
@Table(name = "payroll_settings")
public class PayrollSettings {

    /** 主キー（常に 1）。 */
    @Id
    @Column(name = "id", nullable = false)
    private Short id;

    /** 月平均所定労働時間（時間単価の分母）。 */
    @Column(name = "avg_monthly_hours", nullable = false)
    private BigDecimal avgMonthlyHours;

    /** 健康保険の本人負担率（0〜1）。 */
    @Column(name = "health_employee_rate", nullable = false)
    private BigDecimal healthEmployeeRate;

    /** 厚生年金の本人負担率（0〜1）。 */
    @Column(name = "pension_employee_rate", nullable = false)
    private BigDecimal pensionEmployeeRate;

    /** 雇用保険の本人負担率（0〜1）。 */
    @Column(name = "employment_employee_rate", nullable = false)
    private BigDecimal employmentEmployeeRate;

    /** 健康保険の会社負担率（0〜1）。 */
    @Column(name = "health_employer_rate", nullable = false)
    private BigDecimal healthEmployerRate;

    /** 厚生年金の会社負担率（0〜1）。 */
    @Column(name = "pension_employer_rate", nullable = false)
    private BigDecimal pensionEmployerRate;

    /** 雇用保険の会社負担率（0〜1）。 */
    @Column(name = "employment_employer_rate", nullable = false)
    private BigDecimal employmentEmployerRate;

    /** 労災保険の率（会社負担。0〜1）。 */
    @Column(name = "workers_comp_rate", nullable = false)
    private BigDecimal workersCompRate;

    /** 通勤手当の非課税の上限（月額・円）。 */
    @Column(name = "commute_nontaxable_limit", nullable = false)
    private int commuteNontaxableLimit;

    /** 代休の日を有給にするか（false なら、欠勤と同じ式で控除する）。 */
    @Column(name = "compensatory_paid", nullable = false)
    private boolean compensatoryPaid;

    /** 最後に変更した日時。 */
    @Column(name = "updated_at", nullable = false)
    private Instant updatedAt;

    /** 最後に変更した管理者の主キー（初期の行は null）。 */
    @Column(name = "updated_by_id")
    private Long updatedById;

    /** 同時の更新の検出に使う版（楽観ロック）。 */
    @Version
    @Column(name = "version", nullable = false)
    private long version;

    /** JPA が使う引数なしのコンストラクタ。 */
    protected PayrollSettings() {
    }

    /** 1行だけの主キー。 */
    public static final short ID = 1;

    /**
     * 設定を書き換える（値の検査は {@link PayrollSettingsService} が行う）。
     *
     * @param v    新しい値（率は 0〜1 の小数）
     * @param by   変更した管理者の主キー
     * @param at   変更した日時
     */
    void update(Values v, Long by, Instant at) {
        this.avgMonthlyHours = v.avgMonthlyHours();
        this.healthEmployeeRate = v.healthEmployee();
        this.pensionEmployeeRate = v.pensionEmployee();
        this.employmentEmployeeRate = v.employmentEmployee();
        this.healthEmployerRate = v.healthEmployer();
        this.pensionEmployerRate = v.pensionEmployer();
        this.employmentEmployerRate = v.employmentEmployer();
        this.workersCompRate = v.workersComp();
        this.commuteNontaxableLimit = v.commuteNontaxableLimit();
        this.compensatoryPaid = v.compensatoryPaid();
        this.updatedById = by;
        this.updatedAt = at;
    }

    /**
     * 設定の値の組。
     *
     * @param avgMonthlyHours        月平均所定労働時間
     * @param healthEmployee         健康保険の本人負担率
     * @param pensionEmployee        厚生年金の本人負担率
     * @param employmentEmployee     雇用保険の本人負担率
     * @param healthEmployer         健康保険の会社負担率
     * @param pensionEmployer        厚生年金の会社負担率
     * @param employmentEmployer     雇用保険の会社負担率
     * @param workersComp            労災保険の率
     * @param commuteNontaxableLimit 通勤手当の非課税の上限
     * @param compensatoryPaid       代休を有給にするか
     */
    public record Values(BigDecimal avgMonthlyHours, BigDecimal healthEmployee, BigDecimal pensionEmployee,
                         BigDecimal employmentEmployee, BigDecimal healthEmployer, BigDecimal pensionEmployer,
                         BigDecimal employmentEmployer, BigDecimal workersComp, int commuteNontaxableLimit,
                         boolean compensatoryPaid) {
    }

    /**
     * 計算に使う規則を作る。
     *
     * @param brackets 源泉所得税の区間表（下限の昇順）
     * @return 規則
     */
    public PayrollRules toRules(java.util.List<PayrollRules.Bracket> brackets) {
        return new PayrollRules(avgMonthlyHours, healthEmployeeRate, pensionEmployeeRate, employmentEmployeeRate,
                healthEmployerRate, pensionEmployerRate, employmentEmployerRate, workersCompRate,
                commuteNontaxableLimit, brackets);
    }

    /**
     * 月平均所定労働時間（時間単価の分母） を返す。
     *
     * @return 値
     */
    public BigDecimal getAvgMonthlyHours() {
        return avgMonthlyHours;
    }

    /**
     * 健康保険の本人負担率（0〜1） を返す。
     *
     * @return 値
     */
    public BigDecimal getHealthEmployeeRate() {
        return healthEmployeeRate;
    }

    /**
     * 厚生年金の本人負担率（0〜1） を返す。
     *
     * @return 値
     */
    public BigDecimal getPensionEmployeeRate() {
        return pensionEmployeeRate;
    }

    /**
     * 雇用保険の本人負担率（0〜1） を返す。
     *
     * @return 値
     */
    public BigDecimal getEmploymentEmployeeRate() {
        return employmentEmployeeRate;
    }

    /**
     * 健康保険の会社負担率（0〜1） を返す。
     *
     * @return 値
     */
    public BigDecimal getHealthEmployerRate() {
        return healthEmployerRate;
    }

    /**
     * 厚生年金の会社負担率（0〜1） を返す。
     *
     * @return 値
     */
    public BigDecimal getPensionEmployerRate() {
        return pensionEmployerRate;
    }

    /**
     * 雇用保険の会社負担率（0〜1） を返す。
     *
     * @return 値
     */
    public BigDecimal getEmploymentEmployerRate() {
        return employmentEmployerRate;
    }

    /**
     * 労災保険の率（会社負担。0〜1） を返す。
     *
     * @return 値
     */
    public BigDecimal getWorkersCompRate() {
        return workersCompRate;
    }

    /**
     * 通勤手当の非課税の上限（月額・円） を返す。
     *
     * @return 値
     */
    public int getCommuteNontaxableLimit() {
        return commuteNontaxableLimit;
    }

    /**
     * 代休の日を有給にするか（false なら、欠勤と同じ式で控除する） を返す。
     *
     * @return 値
     */
    public boolean isCompensatoryPaid() {
        return compensatoryPaid;
    }

    /**
     * 最後に変更した日時 を返す。
     *
     * @return 値
     */
    public Instant getUpdatedAt() {
        return updatedAt;
    }

    /**
     * 最後に変更した管理者の主キー（初期の行は null） を返す。
     *
     * @return 値
     */
    public Long getUpdatedById() {
        return updatedById;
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
