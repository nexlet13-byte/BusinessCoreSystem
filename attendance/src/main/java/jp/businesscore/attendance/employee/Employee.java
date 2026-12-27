package jp.businesscore.attendance.employee;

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
import java.time.LocalDate;
import jp.businesscore.attendance.department.Department;
import jp.businesscore.attendance.workpattern.WorkPattern;

/**
 * 社員。ログインの情報に加えて、勤務区分・上長・有効かどうかを持つ。
 *
 * <p>社員番号は、基幹システムの社員コードと同じにできる（突き合わせ用）。退職などは削除せず無効にする。
 */
@Entity
@Table(name = "employees")
public class Employee {

    /** 主キー（自動採番）。 */
    @Id
    @GeneratedValue(strategy = GenerationType.IDENTITY)
    private Long id;

    /** 社員番号（ログインの ID。重複しない。登録後は変えない）。 */
    @Column(name = "employee_no", nullable = false, unique = true, length = 20)
    private String employeeNo;

    /** 氏名。 */
    @Column(nullable = false, length = 100)
    private String name;

    /** パスワードのハッシュ（BCrypt）。平文は保存しない。 */
    @Column(name = "password_hash", nullable = false, length = 100)
    private String passwordHash;

    /** ロール。 */
    @Enumerated(EnumType.STRING)
    @Column(nullable = false, length = 20)
    private Role role;

    /** 勤務区分。 */
    @ManyToOne(fetch = FetchType.LAZY, optional = false)
    @JoinColumn(name = "work_pattern_id", nullable = false)
    private WorkPattern workPattern;

    /** 上長（承認者）。いなければ null。 */
    @ManyToOne(fetch = FetchType.LAZY)
    @JoinColumn(name = "manager_id")
    private Employee manager;

    /** 所属の部署（なければ null。承認ルートの設定に使う）。 */
    @ManyToOne(fetch = FetchType.LAZY)
    @JoinColumn(name = "department_id")
    private Department department;

    /** 入社日（雇入れの日。年次有給休暇の付与の基準。登録されていなければ null で、有給の管理の対象外）。 */
    @Column(name = "hired_on")
    private LocalDate hiredOn;

    /** 有効か（無効な社員はログインできない）。 */
    @Column(nullable = false)
    private boolean active = true;

    /** 同時編集の検出に使う版（楽観ロック）。 */
    @Version
    private long version;

    /** JPA が使う引数なしのコンストラクタ。 */
    protected Employee() {
    }

    /**
     * 社員を作る（上長なし）。
     *
     * @param employeeNo   社員番号
     * @param name         氏名
     * @param passwordHash パスワードのハッシュ（BCrypt）
     * @param role         ロール
     * @param workPattern  勤務区分
     */
    public Employee(String employeeNo, String name, String passwordHash, Role role, WorkPattern workPattern) {
        this.employeeNo = employeeNo;
        this.name = name;
        this.passwordHash = passwordHash;
        this.role = role;
        this.workPattern = workPattern;
    }

    /**
     * 氏名・ロール・勤務区分・上長を書き換える（社員番号は変えない）。
     *
     * @param name        氏名
     * @param role        ロール
     * @param workPattern 勤務区分
     * @param manager     上長（いなければ null）
     */
    public void update(String name, Role role, WorkPattern workPattern, Employee manager) {
        this.name = name;
        this.role = role;
        this.workPattern = workPattern;
        this.manager = manager;
    }

    /**
     * 所属の部署を変える。
     *
     * @param department 部署（なければ null）
     */
    public void assignDepartment(Department department) {
        this.department = department;
    }

    /**
     * 入社日を変える。
     *
     * @param hiredOn 入社日（登録を外すなら null）
     */
    public void assignHiredOn(LocalDate hiredOn) {
        this.hiredOn = hiredOn;
    }

    /**
     * パスワードのハッシュを入れ替える。
     *
     * @param newPasswordHash 新しいハッシュ（BCrypt）
     */
    public void changePasswordHash(String newPasswordHash) {
        this.passwordHash = newPasswordHash;
    }

    /**
     * 有効・無効を切り替える。
     *
     * @param active 有効にするなら true
     */
    public void setActive(boolean active) {
        this.active = active;
    }

    /**
     * 主キーを返す。
     *
     * @return 主キー（未保存なら null）
     */
    public Long getId() {
        return id;
    }

    /**
     * 社員番号を返す。
     *
     * @return 社員番号
     */
    public String getEmployeeNo() {
        return employeeNo;
    }

    /**
     * 氏名を返す。
     *
     * @return 氏名
     */
    public String getName() {
        return name;
    }

    /**
     * パスワードのハッシュを返す。
     *
     * @return BCrypt のハッシュ
     */
    public String getPasswordHash() {
        return passwordHash;
    }

    /**
     * ロールを返す。
     *
     * @return ロール
     */
    public Role getRole() {
        return role;
    }

    /**
     * 勤務区分を返す。
     *
     * @return 勤務区分
     */
    public WorkPattern getWorkPattern() {
        return workPattern;
    }

    /**
     * 所属の部署を返す。
     *
     * @return 部署（なければ null）
     */
    public Department getDepartment() {
        return department;
    }

    /**
     * 入社日を返す。
     *
     * @return 入社日（登録されていなければ null）
     */
    public LocalDate getHiredOn() {
        return hiredOn;
    }

    /**
     * 上長を返す。
     *
     * @return 上長（いなければ null）
     */
    public Employee getManager() {
        return manager;
    }

    /**
     * 有効かを返す。
     *
     * @return 有効なら true
     */
    public boolean isActive() {
        return active;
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
