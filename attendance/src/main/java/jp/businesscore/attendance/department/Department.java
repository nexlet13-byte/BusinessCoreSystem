package jp.businesscore.attendance.department;

import jakarta.persistence.Column;
import jakarta.persistence.Entity;
import jakarta.persistence.GeneratedValue;
import jakarta.persistence.GenerationType;
import jakarta.persistence.Id;
import jakarta.persistence.Table;
import jakarta.persistence.Version;

/** 部署（フラット。階層は持たない）。承認ルートを部署ごとに設定するために使う。 */
@Entity
@Table(name = "departments")
public class Department {

    /** 主キー。 */
    @Id
    @GeneratedValue(strategy = GenerationType.IDENTITY)
    private Long id;

    /** 部署コード（登録後は変えない）。 */
    @Column(nullable = false, unique = true, length = 20)
    private String code;

    /** 部署名。 */
    @Column(nullable = false, unique = true, length = 50)
    private String name;

    /** 有効か（無効にすると、新しく社員には選べない）。 */
    @Column(nullable = false)
    private boolean active = true;

    /** 楽観ロックの版。 */
    @Version
    private long version;

    /** JPA 用。 */
    protected Department() {
    }

    /**
     * 部署を作る。
     *
     * @param code 部署コード
     * @param name 部署名
     */
    public Department(String code, String name) {
        this.code = code;
        this.name = name;
    }

    /**
     * 部署名を変える。
     *
     * @param name 新しい部署名
     */
    public void rename(String name) {
        this.name = name;
    }

    /**
     * 有効・無効を切り替える。
     *
     * @param active 有効なら true
     */
    public void setActive(boolean active) {
        this.active = active;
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
     * 部署コードを返す。
     *
     * @return 部署コード
     */
    public String getCode() {
        return code;
    }

    /**
     * 部署名を返す。
     *
     * @return 部署名
     */
    public String getName() {
        return name;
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
