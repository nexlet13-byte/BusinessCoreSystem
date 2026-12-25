package jp.businesscore.attendance.master;

import jp.businesscore.attendance.department.Department;

/** 部署のマスタの入力フォーム。 */
public class DepartmentForm {

    /** 部署コード（登録後は変えられない）。 */
    private String code;

    /** 部署名。 */
    private String name;

    /** 画面を開いたときの版。 */
    private long version;

    /**
     * 部署から、編集用のフォームを作る。
     *
     * @param d 部署
     * @return フォーム
     */
    public static DepartmentForm from(Department d) {
        DepartmentForm f = new DepartmentForm();
        f.code = d.getCode();
        f.name = d.getName();
        f.version = d.getVersion();
        return f;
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
     * 部署コードを設定する。
     *
     * @param code 部署コード
     */
    public void setCode(String code) {
        this.code = code;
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
     * 部署名を設定する。
     *
     * @param name 部署名
     */
    public void setName(String name) {
        this.name = name;
    }

    /**
     * 版を返す。
     *
     * @return 版
     */
    public long getVersion() {
        return version;
    }

    /**
     * 版を設定する。
     *
     * @param version 版
     */
    public void setVersion(long version) {
        this.version = version;
    }
}
