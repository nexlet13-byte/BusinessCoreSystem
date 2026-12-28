package jp.businesscore.attendance.demo;

import java.time.LocalDate;
import java.util.List;
import java.util.Optional;
import java.util.UUID;
import jp.businesscore.attendance.employee.Employee;
import jp.businesscore.attendance.employee.EmployeeRepository;
import jp.businesscore.attendance.employee.EmployeeService;
import jp.businesscore.attendance.employee.Role;
import jp.businesscore.attendance.workpattern.WorkPattern;
import jp.businesscore.attendance.workpattern.WorkPatternRepository;
import org.springframework.boot.ApplicationArguments;
import org.springframework.boot.ApplicationRunner;
import org.springframework.boot.autoconfigure.condition.ConditionalOnBooleanProperty;
import org.springframework.security.crypto.password.PasswordEncoder;
import org.springframework.stereotype.Component;

/**
 * デモ用の社員（社員・承認者・管理者）を、起動時に作る。
 *
 * <p>{@code attendance.demo.enabled=true} のときだけ動く。パスワードは推測できない乱数で、
 * 画面の「デモユーザーでログイン」からだけ入れる。ローカルで試す専用で、公開する環境では有効にしない。
 */
@Component
@ConditionalOnBooleanProperty("attendance.demo.enabled")
public class DemoUserInitializer implements ApplicationRunner {

    /** デモ社員の定義。ロールごとに1人。 */
    public static final List<DemoUser> DEMO_USERS = List.of(
            new DemoUser(EmployeeService.DEMO_PREFIX + "1", "デモ 社員", Role.EMPLOYEE),
            new DemoUser(EmployeeService.DEMO_PREFIX + "2", "デモ 承認者", Role.APPROVER),
            new DemoUser(EmployeeService.DEMO_PREFIX + "3", "デモ 管理者", Role.ADMIN));

    /** 社員のリポジトリ。 */
    private final EmployeeRepository employees;

    /** 勤務区分のリポジトリ（デモ社員に既定の勤務区分を結びつける）。 */
    private final WorkPatternRepository patterns;

    /** パスワードのエンコーダー（BCrypt）。 */
    private final PasswordEncoder passwordEncoder;

    /**
     * 初期化処理を作る。
     *
     * @param employees       社員のリポジトリ
     * @param patterns        勤務区分のリポジトリ
     * @param passwordEncoder パスワードのエンコーダー
     */
    public DemoUserInitializer(EmployeeRepository employees, WorkPatternRepository patterns,
                               PasswordEncoder passwordEncoder) {
        this.employees = employees;
        this.patterns = patterns;
        this.passwordEncoder = passwordEncoder;
    }

    /**
     * デモ社員がいなければ作る（何度起動しても重複しない）。
     *
     * @param args 起動時の引数（使わない）
     */
    @Override
    public void run(ApplicationArguments args) {
        List<DemoUser> missing = DEMO_USERS.stream()
                .filter(d -> !employees.existsByEmployeeNo(d.employeeNo())).toList();
        if (!missing.isEmpty()) {
            WorkPattern pattern = defaultPattern();
            for (DemoUser d : missing) {
                String randomPassword = UUID.randomUUID().toString();
                employees.save(new Employee(
                        d.employeeNo(), d.name(), passwordEncoder.encode(randomPassword), d.role(), pattern));
            }
        }
        linkDemoManager();
        seedHiredOn();
    }

    /**
     * 入社日が空のデモ社員に、入社日（2年前の同じ日）を入れる。デモ社員は社員マスタから変更できないので、
     * 有給休暇（入社日が基準）を試せるように、起動時に初期値を入れる。
     */
    private void seedHiredOn() {
        LocalDate hiredOn = LocalDate.now().minusYears(2);
        for (DemoUser d : DEMO_USERS) {
            employees.findByEmployeeNo(d.employeeNo()).filter(e -> e.getHiredOn() == null).ifPresent(e -> {
                e.assignHiredOn(hiredOn);
                employees.save(e);
            });
        }
    }

    /**
     * デモの社員（DEMO-1）の上長を、デモの承認者（DEMO-2）にする（上長が未設定のときだけ。申請・承認を試せるように）。
     * 上長がなくても、デモの管理者（DEMO-3）が承認できる。
     */
    private void linkDemoManager() {
        Optional<Employee> member = employees.findByEmployeeNo(EmployeeService.DEMO_PREFIX + "1");
        Optional<Employee> approver = employees.findByEmployeeNo(EmployeeService.DEMO_PREFIX + "2");
        if (member.isPresent() && approver.isPresent() && member.get().getManager() == null) {
            Employee e = member.get();
            e.update(e.getName(), e.getRole(), e.getWorkPattern(), approver.get());
            employees.save(e);
        }
    }

    /**
     * デモ社員に結びつける勤務区分を返す。既定の「標準」を優先し、改名・削除されていれば、有効な先頭の勤務区分を使う。
     *
     * @return 勤務区分
     * @throws IllegalStateException 勤務区分が1つもないとき
     */
    private WorkPattern defaultPattern() {
        return patterns.findByName(WorkPattern.DEFAULT_NAME)
                .or(() -> patterns.findAllByOrderByName().stream().filter(WorkPattern::isActive).findFirst())
                .orElseThrow(() -> new IllegalStateException("デモ社員に結びつける勤務区分がありません"));
    }

    /**
     * デモ社員の定義。
     *
     * @param employeeNo 社員番号
     * @param name       氏名
     * @param role       ロール
     */
    public record DemoUser(String employeeNo, String name, Role role) {
    }
}
