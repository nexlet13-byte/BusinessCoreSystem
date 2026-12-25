package jp.businesscore.attendance.employee;

import jakarta.persistence.Column;
import jakarta.persistence.Entity;
import jakarta.persistence.EnumType;
import jakarta.persistence.Enumerated;
import jakarta.persistence.GeneratedValue;
import jakarta.persistence.GenerationType;
import jakarta.persistence.Id;
import jakarta.persistence.Table;

/**
 * 社員。J1 ではログインに必要な最小の項目だけを持つ（勤務区分・上長などは J2 で足す）。
 *
 * <p>社員番号は、基幹システムの社員コードと同じにできる（突き合わせ用）。
 */
@Entity
@Table(name = "employees")
public class Employee {

    /** 主キー（自動採番）。 */
    @Id
    @GeneratedValue(strategy = GenerationType.IDENTITY)
    private Long id;

    /** 社員番号（ログインの ID。重複しない）。 */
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

    /** JPA が使う引数なしのコンストラクタ。 */
    protected Employee() {
    }

    /**
     * 社員を作る。
     *
     * @param employeeNo   社員番号
     * @param name         氏名
     * @param passwordHash パスワードのハッシュ（BCrypt）
     * @param role         ロール
     */
    public Employee(String employeeNo, String name, String passwordHash, Role role) {
        this.employeeNo = employeeNo;
        this.name = name;
        this.passwordHash = passwordHash;
        this.role = role;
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
}
