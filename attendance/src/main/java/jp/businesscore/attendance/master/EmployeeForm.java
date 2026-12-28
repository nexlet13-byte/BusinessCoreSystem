package jp.businesscore.attendance.master;

import jp.businesscore.attendance.employee.Employee;
import jp.businesscore.attendance.employee.Role;

/** 社員の登録・編集の画面の入力。値の検査は {@code EmployeeService} が行う。 */
public class EmployeeForm {

    /** 社員番号（登録のときだけ入力。編集では変えられない）。 */
    private String employeeNo;

    /** 氏名。 */
    private String name;

    /** ロール。 */
    private Role role = Role.EMPLOYEE;

    /** 勤務区分の主キー。 */
    private Long workPatternId;

    /** 上長の主キー（いなければ null）。 */
    private Long managerId;

    /** 部署の主キー（なければ null）。 */
    private Long departmentId;

    /** 入社日（{@code yyyy-MM-dd}。空なら未登録）。 */
    private String hiredOn;

    /** 初期パスワード（登録のときだけ入力）。 */
    private String password;

    /** 画面を開いたときの版（編集のとき、同時編集の検出に使う）。 */
    private long version;

    /**
     * 社員の内容を入れた入力を作る（編集画面の初期表示用）。
     *
     * @param e 社員
     * @return 入力
     */
    public static EmployeeForm from(Employee e) {
        EmployeeForm f = new EmployeeForm();
        f.employeeNo = e.getEmployeeNo();
        f.name = e.getName();
        f.role = e.getRole();
        f.workPatternId = e.getWorkPattern().getId();
        f.managerId = e.getManager() == null ? null : e.getManager().getId();
        f.departmentId = e.getDepartment() == null ? null : e.getDepartment().getId();
        f.hiredOn = e.getHiredOn() == null ? "" : e.getHiredOn().toString();
        f.version = e.getVersion();
        return f;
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
     * 社員番号を設定する。
     *
     * @param employeeNo 社員番号
     */
    public void setEmployeeNo(String employeeNo) {
        this.employeeNo = employeeNo;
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
     * 氏名を設定する。
     *
     * @param name 氏名
     */
    public void setName(String name) {
        this.name = name;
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
     * ロールを設定する。
     *
     * @param role ロール
     */
    public void setRole(Role role) {
        this.role = role;
    }

    /**
     * 勤務区分の主キーを返す。
     *
     * @return 勤務区分の主キー
     */
    public Long getWorkPatternId() {
        return workPatternId;
    }

    /**
     * 勤務区分の主キーを設定する。
     *
     * @param workPatternId 勤務区分の主キー
     */
    public void setWorkPatternId(Long workPatternId) {
        this.workPatternId = workPatternId;
    }

    /**
     * 上長の主キーを返す。
     *
     * @return 上長の主キー（いなければ null）
     */
    public Long getManagerId() {
        return managerId;
    }

    /**
     * 上長の主キーを設定する。
     *
     * @param managerId 上長の主キー
     */
    public void setManagerId(Long managerId) {
        this.managerId = managerId;
    }

    /**
     * 部署の主キーを返す。
     *
     * @return 主キー（なければ null）
     */
    public Long getDepartmentId() {
        return departmentId;
    }

    /**
     * 部署の主キーを設定する。
     *
     * @param departmentId 主キー（なければ null）
     */
    public void setDepartmentId(Long departmentId) {
        this.departmentId = departmentId;
    }

    /**
     * 入社日を返す。
     *
     * @return 入社日（{@code yyyy-MM-dd}。空なら未登録）
     */
    public String getHiredOn() {
        return hiredOn;
    }

    /**
     * 入社日を設定する。
     *
     * @param hiredOn 入社日（{@code yyyy-MM-dd}。空なら未登録）
     */
    public void setHiredOn(String hiredOn) {
        this.hiredOn = hiredOn;
    }

    /**
     * 初期パスワードを返す。
     *
     * @return 初期パスワード
     */
    public String getPassword() {
        return password;
    }

    /**
     * 初期パスワードを設定する。
     *
     * @param password 初期パスワード
     */
    public void setPassword(String password) {
        this.password = password;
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
