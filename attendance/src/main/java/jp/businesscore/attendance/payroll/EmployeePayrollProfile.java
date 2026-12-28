package jp.businesscore.attendance.payroll;

import jakarta.persistence.Column;
import jakarta.persistence.Entity;
import jakarta.persistence.Id;
import jakarta.persistence.Table;
import jakarta.persistence.Version;
import java.time.Instant;

/** 社員ごとの給与の設定（月給・固定手当・通勤手当・住民税。円）。 */
@Entity
@Table(name = "employee_payroll_profiles")
public class EmployeePayrollProfile {

    /** 社員の主キー。 */
    @Id
    @Column(name = "employee_id", nullable = false)
    private Long employeeId;

    /** 基本給（月給）。 */
    @Column(name = "base_salary", nullable = false)
    private int baseSalary;

    /** 固定手当（割増賃金の基礎に入れる）。 */
    @Column(name = "fixed_allowance", nullable = false)
    private int fixedAllowance;

    /** 通勤手当（割増賃金の基礎から除く）。 */
    @Column(name = "commute_allowance", nullable = false)
    private int commuteAllowance;

    /** 住民税の月額。 */
    @Column(name = "resident_tax", nullable = false)
    private int residentTax;

    /** 最後に変更した日時。 */
    @Column(name = "updated_at", nullable = false)
    private Instant updatedAt;

    /** 最後に変更した管理者の主キー。 */
    @Column(name = "updated_by_id", nullable = false)
    private Long updatedById;

    /** 同時の更新の検出に使う版（楽観ロック）。 */
    @Version
    @Column(name = "version", nullable = false)
    private long version;

    /** JPA が使う引数なしのコンストラクタ。 */
    protected EmployeePayrollProfile() {
    }

    /**
     * 社員の給与の設定を作る。
     *
     * @param employeeId 社員の主キー
     * @param baseSalary 基本給
     * @param fixed      固定手当
     * @param commute    通勤手当
     * @param residentTax 住民税の月額
     * @param by         変更した管理者の主キー
     * @param at         変更した日時
     */
    EmployeePayrollProfile(Long employeeId, int baseSalary, int fixed, int commute, int residentTax, Long by,
                           Instant at) {
        this.employeeId = employeeId;
        update(baseSalary, fixed, commute, residentTax, by, at);
    }

    /**
     * 値を書き換える（検査は {@link PayrollProfileService} が行う）。
     *
     * @param baseSalary 基本給
     * @param fixed      固定手当
     * @param commute    通勤手当
     * @param residentTax 住民税の月額
     * @param by         変更した管理者の主キー
     * @param at         変更した日時
     */
    void update(int baseSalary, int fixed, int commute, int residentTax, Long by, Instant at) {
        this.baseSalary = baseSalary;
        this.fixedAllowance = fixed;
        this.commuteAllowance = commute;
        this.residentTax = residentTax;
        this.updatedById = by;
        this.updatedAt = at;
    }

    /**
     * 社員の主キー を返す。
     *
     * @return 値
     */
    public Long getEmployeeId() {
        return employeeId;
    }

    /**
     * 基本給（月給） を返す。
     *
     * @return 値
     */
    public int getBaseSalary() {
        return baseSalary;
    }

    /**
     * 固定手当（割増賃金の基礎に入れる） を返す。
     *
     * @return 値
     */
    public int getFixedAllowance() {
        return fixedAllowance;
    }

    /**
     * 通勤手当（割増賃金の基礎から除く） を返す。
     *
     * @return 値
     */
    public int getCommuteAllowance() {
        return commuteAllowance;
    }

    /**
     * 住民税の月額 を返す。
     *
     * @return 値
     */
    public int getResidentTax() {
        return residentTax;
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
     * 最後に変更した管理者の主キー を返す。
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
