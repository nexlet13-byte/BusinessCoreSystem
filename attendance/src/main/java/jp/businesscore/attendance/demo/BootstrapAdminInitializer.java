package jp.businesscore.attendance.demo;

import jp.businesscore.attendance.employee.EmployeeRepository;
import jp.businesscore.attendance.employee.EmployeeService;
import jp.businesscore.attendance.employee.Role;
import jp.businesscore.attendance.workpattern.WorkPattern;
import jp.businesscore.attendance.workpattern.WorkPatternRepository;
import org.springframework.beans.factory.annotation.Value;
import org.springframework.boot.ApplicationArguments;
import org.springframework.boot.ApplicationRunner;
import org.springframework.boot.autoconfigure.condition.ConditionalOnProperty;
import org.springframework.stereotype.Component;

/**
 * 最初の管理者を、環境変数の指定から1人だけ作る（デモを無効にした環境で、最初にログインできるようにする）。
 *
 * <p>パスワードが指定されていて、デモ社員以外の社員が1人もいないときだけ作る。作ったあとは何もしない。
 * パスワードは、管理者が最初のログインのあとに「パスワード変更」で変える。
 */
@Component
@ConditionalOnProperty(name = "attendance.bootstrap-admin.password")
public class BootstrapAdminInitializer implements ApplicationRunner {

    /** 社員のリポジトリ。 */
    private final EmployeeRepository employees;

    /** 勤務区分のリポジトリ。 */
    private final WorkPatternRepository patterns;

    /** 社員のサービス（登録の規則をそのまま使う）。 */
    private final EmployeeService service;

    /** 最初の管理者の社員番号。 */
    private final String employeeNo;

    /** 最初の管理者の氏名。 */
    private final String name;

    /** 最初の管理者の初期パスワード。 */
    private final String password;

    /**
     * 初期化処理を作る。
     *
     * @param employees  社員のリポジトリ
     * @param patterns   勤務区分のリポジトリ
     * @param service    社員のサービス
     * @param employeeNo 最初の管理者の社員番号（{@code attendance.bootstrap-admin.employee-no}）
     * @param name       氏名（{@code attendance.bootstrap-admin.name}）
     * @param password   初期パスワード（{@code attendance.bootstrap-admin.password}）
     */
    public BootstrapAdminInitializer(EmployeeRepository employees, WorkPatternRepository patterns,
                                     EmployeeService service,
                                     @Value("${attendance.bootstrap-admin.employee-no:admin}") String employeeNo,
                                     @Value("${attendance.bootstrap-admin.name:管理者}") String name,
                                     @Value("${attendance.bootstrap-admin.password}") String password) {
        this.employees = employees;
        this.patterns = patterns;
        this.service = service;
        this.employeeNo = employeeNo;
        this.name = name;
        this.password = password;
    }

    /**
     * デモ社員以外の社員がいなければ、最初の管理者を登録する。
     *
     * @param args 起動時の引数（使わない）
     */
    @Override
    public void run(ApplicationArguments args) {
        if (employees.existsByEmployeeNoNotStartingWith(EmployeeService.DEMO_PREFIX)) {
            return;
        }
        WorkPattern pattern = patterns.findByName(WorkPattern.DEFAULT_NAME)
                .or(() -> patterns.findAllByOrderByName().stream().filter(WorkPattern::isActive).findFirst())
                .orElseThrow(() -> new IllegalStateException("勤務区分がありません"));
        service.register(employeeNo, new EmployeeService.Details(name, Role.ADMIN, pattern.getId(), null), password);
    }
}
