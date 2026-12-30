package jp.businesscore.attendance;

import java.time.LocalDate;
import static org.assertj.core.api.Assertions.assertThat;
import static org.assertj.core.api.Assertions.assertThatThrownBy;

import java.time.DayOfWeek;
import java.time.LocalTime;
import java.util.Set;
import jp.businesscore.attendance.common.BusinessRuleException;
import jp.businesscore.attendance.employee.Employee;
import jp.businesscore.attendance.employee.EmployeeRepository;
import jp.businesscore.attendance.employee.EmployeeService;
import jp.businesscore.attendance.employee.EmployeeUserDetailsService;
import jp.businesscore.attendance.employee.Role;
import jp.businesscore.attendance.workpattern.WorkPattern;
import jp.businesscore.attendance.workpattern.WorkPatternRepository;
import jp.businesscore.attendance.workpattern.WorkPatternService;
import org.junit.jupiter.api.Test;
import org.springframework.beans.factory.annotation.Autowired;
import org.springframework.boot.test.context.SpringBootTest;
import org.springframework.context.annotation.Import;
import org.springframework.security.crypto.password.PasswordEncoder;

/** 社員の登録・更新・パスワードの再設定・有効無効の規則を確かめる。 */
@SpringBootTest
@Import(PostgresTestConfig.class)
class EmployeeServiceTest {

    /** 社員のサービス。 */
    @Autowired
    private EmployeeService service;

    /** 勤務区分のサービス。 */
    @Autowired
    private WorkPatternService patternService;

    /** 勤務区分のリポジトリ。 */
    @Autowired
    private WorkPatternRepository patterns;

    /** 社員のリポジトリ（デモ社員を直接作るのに使う）。 */
    @Autowired
    private EmployeeRepository employees;

    /** ログイン用のユーザー読み込み。 */
    @Autowired
    private EmployeeUserDetailsService userDetails;

    /** パスワードのエンコーダー。 */
    @Autowired
    private PasswordEncoder encoder;

    /**
     * 既定の勤務区分の主キーを返す。
     *
     * @return 「標準」の主キー
     */
    private Long standardId() {
        return patterns.findByName(WorkPattern.DEFAULT_NAME).orElseThrow().getId();
    }

    /**
     * 氏名・ロール・「標準」の勤務区分・上長なしの内容を作る。
     *
     * @param role ロール
     * @return 内容
     */
    private EmployeeService.Details details(Role role) {
        return new EmployeeService.Details("試験 太郎", role, standardId(), null);
    }

    /** 登録できる。パスワードは BCrypt のハッシュで保存され、前後の空白は社員番号から除かれる。 */
    @Test
    void registersEmployee() {
        String no = TestSupport.uniqueEmployeeNo();

        Employee e = service.register(" " + no + " ", details(Role.APPROVER), "password-1");

        assertThat(e.getEmployeeNo()).isEqualTo(no);
        assertThat(e.getRole()).isEqualTo(Role.APPROVER);
        assertThat(e.isActive()).isTrue();
        assertThat(e.getWorkPattern().getName()).isEqualTo("標準");
        assertThat(e.getPasswordHash()).isNotEqualTo("password-1");
        assertThat(encoder.matches("password-1", e.getPasswordHash())).isTrue();
    }

    /** 同じ社員番号は登録できない。 */
    @Test
    void rejectsDuplicateEmployeeNo() {
        String no = TestSupport.uniqueEmployeeNo();
        service.register(no, details(Role.EMPLOYEE), "password-1");

        assertThatThrownBy(() -> service.register(no, details(Role.EMPLOYEE), "password-1"))
                .isInstanceOf(BusinessRuleException.class).hasMessageContaining("登録済み");
    }

    /** 社員番号の形が違うと登録できない（空、記号、21文字）。 */
    @Test
    void rejectsInvalidEmployeeNoFormat() {
        for (String bad : new String[] {"", "  ", "A B", "A_1", "日本語", "A".repeat(21)}) {
            assertThatThrownBy(() -> service.register(bad, details(Role.EMPLOYEE), "password-1"))
                    .as("社員番号 [%s]", bad).isInstanceOf(BusinessRuleException.class);
        }
        assertThat(service.register("A".repeat(20), details(Role.EMPLOYEE), "password-1")).isNotNull();
    }

    /** デモ社員の番号（DEMO- で始まる。大文字小文字を問わない）は登録できない。 */
    @Test
    void rejectsDemoPrefix() {
        for (String no : new String[] {"DEMO-9", "demo-9", "Demo-x"}) {
            assertThatThrownBy(() -> service.register(no, details(Role.ADMIN), "password-1"))
                    .as("社員番号 %s", no).isInstanceOf(BusinessRuleException.class).hasMessageContaining("デモ用");
        }
    }

    /** パスワードは8文字以上64文字以下。 */
    @Test
    void validatesPasswordLength() {
        assertThatThrownBy(() -> service.register(TestSupport.uniqueEmployeeNo(), details(Role.EMPLOYEE), "1234567"))
                .isInstanceOf(BusinessRuleException.class);
        assertThatThrownBy(() -> service.register(TestSupport.uniqueEmployeeNo(), details(Role.EMPLOYEE), null))
                .isInstanceOf(BusinessRuleException.class);
        assertThatThrownBy(() -> service.register(TestSupport.uniqueEmployeeNo(), details(Role.EMPLOYEE), "x".repeat(65)))
                .isInstanceOf(BusinessRuleException.class);
        assertThat(service.register(TestSupport.uniqueEmployeeNo(), details(Role.EMPLOYEE), "12345678")).isNotNull();
        assertThat(service.register(TestSupport.uniqueEmployeeNo(), details(Role.EMPLOYEE), "x".repeat(64))).isNotNull();
    }

    /** 氏名・ロール・勤務区分は必須。 */
    @Test
    void requiresNameRoleAndPattern() {
        String no = TestSupport.uniqueEmployeeNo();
        assertThatThrownBy(() -> service.register(no, new EmployeeService.Details(" ", Role.EMPLOYEE, standardId(), null), "password-1"))
                .isInstanceOf(BusinessRuleException.class);
        assertThatThrownBy(() -> service.register(no, new EmployeeService.Details("氏名", null, standardId(), null), "password-1"))
                .isInstanceOf(BusinessRuleException.class);
        assertThatThrownBy(() -> service.register(no, new EmployeeService.Details("氏名", Role.EMPLOYEE, null, null), "password-1"))
                .isInstanceOf(BusinessRuleException.class);
        assertThatThrownBy(() -> service.register(no, new EmployeeService.Details("氏名", Role.EMPLOYEE, -5L, null), "password-1"))
                .isInstanceOf(BusinessRuleException.class);
    }

    /** 無効な勤務区分は新しく選べない。 */
    @Test
    void rejectsInactiveWorkPattern() {
        WorkPattern p = patternService.create(TestSupport.uniqueName("無効"), LocalTime.of(9, 0), LocalTime.of(17, 0),
                45, Set.of(DayOfWeek.SUNDAY), DayOfWeek.SUNDAY);
        patternService.setActive(p.getId(), false);

        assertThatThrownBy(() -> service.register(TestSupport.uniqueEmployeeNo(),
                new EmployeeService.Details("氏名", Role.EMPLOYEE, p.getId(), null), "password-1"))
                .isInstanceOf(BusinessRuleException.class).hasMessageContaining("無効な勤務区分");
    }

    /** 上長は、有効な社員から選べる。自分自身・無効な社員は選べない。 */
    @Test
    void validatesManager() {
        Employee boss = service.register(TestSupport.uniqueEmployeeNo(), details(Role.APPROVER), "password-1");
        Employee e = service.register(TestSupport.uniqueEmployeeNo(),
                new EmployeeService.Details("部下", Role.EMPLOYEE, standardId(), boss.getId()), "password-1");
        assertThat(e.getManager().getId()).isEqualTo(boss.getId());

        assertThatThrownBy(() -> service.update(e.getId(), e.getVersion(),
                new EmployeeService.Details("部下", Role.EMPLOYEE, standardId(), e.getId()), "ADM"))
                .isInstanceOf(BusinessRuleException.class).hasMessageContaining("自分自身を上長");

        Employee retired = service.register(TestSupport.uniqueEmployeeNo(), details(Role.APPROVER), "password-1");
        service.setActive(retired.getId(), false, "ADM");
        Employee other = service.register(TestSupport.uniqueEmployeeNo(), details(Role.EMPLOYEE), "password-1");
        assertThatThrownBy(() -> service.update(other.getId(), other.getVersion(),
                new EmployeeService.Details("氏名", Role.EMPLOYEE, standardId(), retired.getId()), "ADM"))
                .isInstanceOf(BusinessRuleException.class).hasMessageContaining("無効な社員");
    }

    /** 更新できる（社員番号は変わらない）。 */
    @Test
    void updatesEmployee() {
        Employee e = service.register(TestSupport.uniqueEmployeeNo(), details(Role.EMPLOYEE), "password-1");

        Employee updated = service.update(e.getId(), e.getVersion(),
                new EmployeeService.Details("改名後", Role.APPROVER, standardId(), null), "ADM");

        assertThat(updated.getName()).isEqualTo("改名後");
        assertThat(updated.getRole()).isEqualTo(Role.APPROVER);
        assertThat(updated.getEmployeeNo()).isEqualTo(e.getEmployeeNo());
    }

    /** 他の人が先に更新していたら（版が違えば）更新できない。 */
    @Test
    void detectsConcurrentUpdate() {
        Employee e = service.register(TestSupport.uniqueEmployeeNo(), details(Role.EMPLOYEE), "password-1");
        long staleVersion = e.getVersion();
        service.update(e.getId(), staleVersion, new EmployeeService.Details("一人目", Role.EMPLOYEE, standardId(), null), "ADM");

        assertThatThrownBy(() -> service.update(e.getId(), staleVersion,
                new EmployeeService.Details("二人目", Role.EMPLOYEE, standardId(), null), "ADM"))
                .isInstanceOf(BusinessRuleException.class).hasMessageContaining("他の人が先に更新");
    }

    /** 自分自身のロールは、管理者から変えられない。他の人の管理者は変えられる。 */
    @Test
    void adminCannotDemoteSelf() {
        Employee admin = service.register(TestSupport.uniqueEmployeeNo(), details(Role.ADMIN), "password-1");

        assertThatThrownBy(() -> service.update(admin.getId(), admin.getVersion(), details(Role.EMPLOYEE),
                admin.getEmployeeNo())).isInstanceOf(BusinessRuleException.class).hasMessageContaining("自分自身のロール");
        assertThat(service.update(admin.getId(), admin.getVersion(), details(Role.EMPLOYEE), "OTHER-ADMIN").getRole())
                .isEqualTo(Role.EMPLOYEE);
    }

    /** 自分自身は無効にできない。無効にすると、そのユーザーはログインできない（disabled）。有効に戻せる。 */
    @Test
    void deactivationRules() {
        Employee e = service.register(TestSupport.uniqueEmployeeNo(), details(Role.EMPLOYEE), "password-1");

        assertThatThrownBy(() -> service.setActive(e.getId(), false, e.getEmployeeNo()))
                .isInstanceOf(BusinessRuleException.class).hasMessageContaining("自分自身");
        assertThat(userDetails.loadUserByUsername(e.getEmployeeNo()).isEnabled()).isTrue();

        service.setActive(e.getId(), false, "ADM");
        assertThat(userDetails.loadUserByUsername(e.getEmployeeNo()).isEnabled()).isFalse();

        service.setActive(e.getId(), true, "ADM");
        assertThat(userDetails.loadUserByUsername(e.getEmployeeNo()).isEnabled()).isTrue();
    }

    /** パスワードを再設定できる（新しいパスワードで照合でき、規則に反すると失敗）。 */
    @Test
    void resetsPassword() {
        Employee e = service.register(TestSupport.uniqueEmployeeNo(), details(Role.EMPLOYEE), "password-1");

        service.resetPassword(e.getId(), "brand-new-pass", "ADM");

        Employee reloaded = service.get(e.getId());
        assertThat(encoder.matches("brand-new-pass", reloaded.getPasswordHash())).isTrue();
        assertThat(encoder.matches("password-1", reloaded.getPasswordHash())).isFalse();
        assertThatThrownBy(() -> service.resetPassword(e.getId(), "short", "ADM")).isInstanceOf(BusinessRuleException.class);
    }

    /** パスワードは文字数だけでなく UTF-8 で72バイト以内（日本語は24文字まで可、25文字で不可）。登録・再設定のどちらも。 */
    @Test
    void rejectsPasswordOver72Bytes() {
        String ok = "あ".repeat(24);
        String tooLong = "あ".repeat(25);
        Employee e = service.register(TestSupport.uniqueEmployeeNo(), details(Role.EMPLOYEE), ok);
        assertThat(encoder.matches(ok, e.getPasswordHash())).isTrue();

        assertThatThrownBy(() -> service.register(TestSupport.uniqueEmployeeNo(), details(Role.EMPLOYEE), tooLong))
                .isInstanceOf(BusinessRuleException.class).hasMessageContaining("72バイト");
        assertThatThrownBy(() -> service.resetPassword(e.getId(), tooLong, "ADM"))
                .isInstanceOf(BusinessRuleException.class);
        service.resetPassword(e.getId(), "い".repeat(24), "ADM");
    }

    /** 自分自身のパスワードは、管理者の再設定では変えられない（現在のパスワードの確認が要る変更画面を使う）。 */
    @Test
    void cannotResetOwnPassword() {
        Employee admin = service.register(TestSupport.uniqueEmployeeNo(), details(Role.ADMIN), "password-1");

        assertThatThrownBy(() -> service.resetPassword(admin.getId(), "another-pass-9", admin.getEmployeeNo()))
                .isInstanceOf(BusinessRuleException.class).hasMessageContaining("パスワード変更");
        assertThat(encoder.matches("password-1", service.get(admin.getId()).getPasswordHash())).isTrue();
    }

    /** デモ社員（DEMO-）は、更新・パスワード再設定・無効化ができない（デモログインが壊れるため）。 */
    @Test
    void demoEmployeesCannotBeModified() {
        Employee demo = employees.findByEmployeeNo("DEMO-T1").orElseGet(() -> employees.save(new Employee(
                "DEMO-T1", "デモ試験", "hash", Role.EMPLOYEE, patterns.findByName(WorkPattern.DEFAULT_NAME).orElseThrow())));

        assertThatThrownBy(() -> service.update(demo.getId(), demo.getVersion(), details(Role.ADMIN), "ADM"))
                .isInstanceOf(BusinessRuleException.class).hasMessageContaining("デモ社員");
        assertThatThrownBy(() -> service.resetPassword(demo.getId(), "password-1", "ADM"))
                .isInstanceOf(BusinessRuleException.class);
        assertThatThrownBy(() -> service.setActive(demo.getId(), false, "ADM"))
                .isInstanceOf(BusinessRuleException.class);
    }

    /** 全角スペースだけの氏名は登録できない。氏名は100文字ちょうどまで。 */
    @Test
    void validatesNameStripAndLength() {
        assertThatThrownBy(() -> service.register(TestSupport.uniqueEmployeeNo(),
                new EmployeeService.Details("\u3000\u3000", Role.EMPLOYEE, standardId(), null), "password-1"))
                .isInstanceOf(BusinessRuleException.class);
        assertThat(service.register(TestSupport.uniqueEmployeeNo(),
                new EmployeeService.Details("あ".repeat(100), Role.EMPLOYEE, standardId(), null), "password-1"))
                .isNotNull();
        assertThatThrownBy(() -> service.register(TestSupport.uniqueEmployeeNo(),
                new EmployeeService.Details("あ".repeat(101), Role.EMPLOYEE, standardId(), null), "password-1"))
                .isInstanceOf(BusinessRuleException.class);
    }

    /** 上長に選べるのは、承認者か管理者のロールの社員だけ（社員ロールの人は承認できないため）。 */
    @Test
    void managerMustBeApproverOrAdmin() {
        Employee plain = service.register(TestSupport.uniqueEmployeeNo(), details(Role.EMPLOYEE), "password-1");
        Employee admin = service.register(TestSupport.uniqueEmployeeNo(), details(Role.ADMIN), "password-1");

        assertThatThrownBy(() -> service.register(TestSupport.uniqueEmployeeNo(),
                new EmployeeService.Details("部下", Role.EMPLOYEE, standardId(), plain.getId()), "password-1"))
                .isInstanceOf(BusinessRuleException.class).hasMessageContaining("承認者か管理者");
        Employee e = service.register(TestSupport.uniqueEmployeeNo(),
                new EmployeeService.Details("部下", Role.EMPLOYEE, standardId(), admin.getId()), "password-1");
        assertThat(e.getManager().getId()).isEqualTo(admin.getId());
    }

    /** すでに割り当てた勤務区分・上長が、あとで無効になっても、そのまま保ったまま他の項目を更新できる。 */
    @Test
    void keepsInactivePatternAndManagerOnUpdate() {
        WorkPattern p = patternService.create(TestSupport.uniqueName("旧"), LocalTime.of(9, 0), LocalTime.of(17, 0),
                45, Set.of(DayOfWeek.SUNDAY), DayOfWeek.SUNDAY);
        Employee boss = service.register(TestSupport.uniqueEmployeeNo(), details(Role.APPROVER), "password-1");
        Employee e = service.register(TestSupport.uniqueEmployeeNo(),
                new EmployeeService.Details("部下", Role.EMPLOYEE, p.getId(), boss.getId()), "password-1");
        patternService.setActive(p.getId(), false);
        service.setActive(boss.getId(), false, "ADM");

        Employee updated = service.update(e.getId(), service.get(e.getId()).getVersion(),
                new EmployeeService.Details("改名", Role.EMPLOYEE, p.getId(), boss.getId()), "ADM");

        assertThat(updated.getName()).isEqualTo("改名");
        assertThat(updated.getWorkPattern().getId()).isEqualTo(p.getId());
        assertThat(updated.getManager().getId()).isEqualTo(boss.getId());
    }

    /** 入社日つきで登録できる。更新で変えられ、空にすれば登録が外れる。 */
    @Test
    void registersAndUpdatesHiredOn() {
        LocalDate hired = LocalDate.of(2024, 4, 1);
        Employee e = service.register(TestSupport.uniqueEmployeeNo(), new EmployeeService.Details("入社日あり",
                Role.EMPLOYEE, standardId(), null, null, hired), "password-1");
        assertThat(service.get(e.getId()).getHiredOn()).isEqualTo(hired);

        service.update(e.getId(), service.get(e.getId()).getVersion(), new EmployeeService.Details("入社日あり",
                Role.EMPLOYEE, standardId(), null, null, hired.plusDays(1)), "ADM");
        assertThat(service.get(e.getId()).getHiredOn()).isEqualTo(hired.plusDays(1));

        service.update(e.getId(), service.get(e.getId()).getVersion(), details(Role.EMPLOYEE), "ADM");
        assertThat(service.get(e.getId()).getHiredOn()).as("入社日なしで更新すると、登録が外れる").isNull();
    }

    /** 入社日は、1950年から、1年先までの日付にする（登録・更新・単独の変更のどれでも）。 */
    @Test
    void hiredOnMustBeInRange() {
        // 入社日の範囲は日本時間の今日で決まる（CI は UTC なので、日本時間の0〜9時は日付がずれて落ちていた）
        LocalDate today = LocalDate.now(java.time.ZoneId.of("Asia/Tokyo"));
        assertThatThrownBy(() -> service.register(TestSupport.uniqueEmployeeNo(), new EmployeeService.Details("範囲外",
                Role.EMPLOYEE, standardId(), null, null, LocalDate.of(1949, 12, 31)), "password-1"))
                .isInstanceOf(BusinessRuleException.class).hasMessageContaining("入社日は、1950年から");
        Employee e = service.register(TestSupport.uniqueEmployeeNo(), new EmployeeService.Details("範囲内",
                Role.EMPLOYEE, standardId(), null, null, LocalDate.of(1950, 1, 1)), "password-1");
        assertThatThrownBy(() -> service.update(e.getId(), service.get(e.getId()).getVersion(),
                new EmployeeService.Details("範囲外", Role.EMPLOYEE, standardId(), null, null, today.plusYears(1).plusDays(1)),
                "ADM")).isInstanceOf(BusinessRuleException.class).hasMessageContaining("入社日は");
        assertThatThrownBy(() -> service.setHiredOn(e.getId(), today.plusYears(1).plusDays(1)))
                .isInstanceOf(BusinessRuleException.class);
        service.setHiredOn(e.getId(), today.plusYears(1));
        assertThat(service.get(e.getId()).getHiredOn()).isEqualTo(today.plusYears(1));
    }

    /** 入社日を変えない更新は、入社日の範囲を検査しない（以前に登録した値で、氏名などの更新を止めない）。 */
    @Test
    void unchangedHiredOnIsNotRevalidated() {
        Employee e = service.register(TestSupport.uniqueEmployeeNo(), details(Role.EMPLOYEE), "password-1");
        Employee stored = employees.findById(e.getId()).orElseThrow();
        stored.assignHiredOn(LocalDate.of(1940, 1, 1));
        employees.saveAndFlush(stored);

        Employee updated = service.update(e.getId(), employees.findById(e.getId()).orElseThrow().getVersion(),
                new EmployeeService.Details("改名", Role.EMPLOYEE, standardId(), null, null, LocalDate.of(1940, 1, 1)),
                "ADM");

        assertThat(updated.getName()).isEqualTo("改名");
        assertThat(updated.getHiredOn()).isEqualTo(LocalDate.of(1940, 1, 1));
    }
}
