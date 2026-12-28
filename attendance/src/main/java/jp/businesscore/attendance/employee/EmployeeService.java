package jp.businesscore.attendance.employee;

import java.nio.charset.StandardCharsets;
import java.time.Clock;
import java.time.LocalDate;
import java.util.List;
import java.util.Locale;
import java.util.regex.Pattern;
import jp.businesscore.attendance.common.BusinessRuleException;
import jp.businesscore.attendance.common.NotFoundException;
import jp.businesscore.attendance.department.Department;
import jp.businesscore.attendance.department.DepartmentRepository;
import jp.businesscore.attendance.paidleave.PaidLeaveGrantRepository;
import jp.businesscore.attendance.workpattern.WorkPattern;
import jp.businesscore.attendance.workpattern.WorkPatternRepository;
import org.springframework.security.crypto.password.PasswordEncoder;
import org.springframework.stereotype.Service;
import org.springframework.transaction.annotation.Transactional;

/** 社員の登録・更新・パスワードの再設定・有効無効の切り替え（規則の検査もここで行う）。 */
@Service
@Transactional
public class EmployeeService {

    /** パスワードの最小の長さ。 */
    public static final int MIN_PASSWORD_LENGTH = 8;

    /** パスワードの最大の長さ（文字数）。 */
    public static final int MAX_PASSWORD_LENGTH = 64;

    /** パスワードの最大のバイト数（BCrypt は UTF-8 で 72 バイトまで。日本語は1文字3バイト）。 */
    public static final int MAX_PASSWORD_BYTES = 72;

    /** デモ社員の社員番号の接頭辞。本物の社員には使わせず、デモ社員は画面から変更できない。 */
    public static final String DEMO_PREFIX = "DEMO-";

    /** 入社日として受け付ける最も古い日付。 */
    private static final LocalDate EARLIEST_HIRED_ON = LocalDate.of(1950, 1, 1);

    /** 社員番号の形（英数字とハイフン、20文字以内）。 */
    private static final Pattern EMPLOYEE_NO = Pattern.compile("^[A-Za-z0-9-]{1,20}$");

    /** 氏名の最大の長さ。 */
    private static final int MAX_NAME_LENGTH = 100;

    /** 社員のリポジトリ。 */
    private final EmployeeRepository employees;

    /** 勤務区分のリポジトリ。 */
    private final WorkPatternRepository patterns;

    /** 部署のリポジトリ。 */
    private final DepartmentRepository departments;

    /** パスワードのエンコーダー。 */
    private final PasswordEncoder passwordEncoder;

    /** 有給休暇の付与のリポジトリ（入社日を変えたときの注意の判定に使う）。 */
    private final PaidLeaveGrantRepository grants;

    /** 時計（入社日の範囲の検査に使う）。 */
    private final Clock clock;

    /**
     * サービスを作る。
     *
     * @param employees       社員のリポジトリ
     * @param patterns        勤務区分のリポジトリ
     * @param departments     部署のリポジトリ
     * @param passwordEncoder パスワードのエンコーダー
     * @param grants          有給休暇の付与のリポジトリ
     * @param clock           時計
     */
    public EmployeeService(EmployeeRepository employees, WorkPatternRepository patterns,
                           DepartmentRepository departments, PasswordEncoder passwordEncoder,
                           PaidLeaveGrantRepository grants, Clock clock) {
        this.employees = employees;
        this.patterns = patterns;
        this.departments = departments;
        this.passwordEncoder = passwordEncoder;
        this.grants = grants;
        this.clock = clock;
    }

    /**
     * 社員の登録・更新で指定する内容（社員番号とパスワード以外）。
     *
     * @param name          氏名
     * @param role          ロール
     * @param workPatternId 勤務区分の主キー
     * @param managerId     上長の主キー（いなければ null）
     * @param departmentId  部署の主キー（なければ null）
     * @param hiredOn       入社日（雇入れの日。有給休暇の付与の基準になる。なければ null。更新では、null なら入社日の登録を外す）
     */
    public record Details(String name, Role role, Long workPatternId, Long managerId, Long departmentId,
                          LocalDate hiredOn) {

        /**
         * 入社日なしの内容を作る。
         *
         * @param name          氏名
         * @param role          ロール
         * @param workPatternId 勤務区分の主キー
         * @param managerId     上長の主キー（いなければ null）
         * @param departmentId  部署の主キー（なければ null）
         */
        public Details(String name, Role role, Long workPatternId, Long managerId, Long departmentId) {
            this(name, role, workPatternId, managerId, departmentId, null);
        }

        /**
         * 部署・入社日なしの内容を作る。
         *
         * @param name          氏名
         * @param role          ロール
         * @param workPatternId 勤務区分の主キー
         * @param managerId     上長の主キー（いなければ null）
         */
        public Details(String name, Role role, Long workPatternId, Long managerId) {
            this(name, role, workPatternId, managerId, null, null);
        }
    }

    /**
     * 全社員を、社員番号の順で返す（無効な社員も含む）。
     *
     * @return 社員の一覧
     */
    @Transactional(readOnly = true)
    public List<Employee> findAll() {
        return employees.findAllByOrderByEmployeeNo();
    }

    /**
     * 社員を1件取得する。
     *
     * @param id 主キー
     * @return 社員
     * @throws NotFoundException 見つからないとき
     */
    @Transactional(readOnly = true)
    public Employee get(Long id) {
        return employees.findById(id).orElseThrow(() -> new NotFoundException("社員 " + id));
    }

    /**
     * 社員を登録する。
     *
     * @param employeeNo  社員番号（英数字とハイフン、20文字以内。{@code DEMO-} で始まる番号は使えない）
     * @param details     氏名・ロール・勤務区分・上長
     * @param rawPassword 初期パスワード（平文。保存するのはハッシュ）
     * @return 登録した社員
     * @throws BusinessRuleException 規則に反するとき
     */
    public Employee register(String employeeNo, Details details, String rawPassword) {
        String no = employeeNo == null ? "" : employeeNo.strip();
        if (!EMPLOYEE_NO.matcher(no).matches()) {
            throw new BusinessRuleException("社員番号は、英数字とハイフンで20文字以内にしてください。");
        }
        if (isDemoNo(no)) {
            throw new BusinessRuleException("「" + DEMO_PREFIX + "」で始まる社員番号は、デモ用なので使えません。");
        }
        if (employees.existsByEmployeeNo(no)) {
            throw new BusinessRuleException("この社員番号は登録済みです。");
        }
        validatePassword(rawPassword);
        String name = validateName(details.name());
        Role role = requireRole(details.role());
        WorkPattern pattern = selectablePattern(details.workPatternId(), null);
        Employee manager = selectableManager(details.managerId(), null);
        Employee e = new Employee(no, name, passwordEncoder.encode(rawPassword), role, pattern);
        e.update(name, role, pattern, manager);
        e.assignDepartment(selectableDepartment(details.departmentId(), null));
        e.assignHiredOn(validHiredOn(details.hiredOn()));
        return employees.save(e);
    }

    /**
     * 社員の氏名・ロール・勤務区分・上長を更新する。
     *
     * @param id              主キー
     * @param expectedVersion 画面を開いたときの版（他の人が先に更新していたら失敗させる）
     * @param details         新しい内容
     * @param actingEmployeeNo 操作している管理者の社員番号（自分自身のロールは降格できない）
     * @return 更新した社員
     * @throws BusinessRuleException 規則に反するとき、または他の人が先に更新したとき
     */
    public Employee update(Long id, long expectedVersion, Details details, String actingEmployeeNo) {
        Employee e = get(id);
        requireNotDemo(e);
        if (e.getVersion() != expectedVersion) {
            throw new BusinessRuleException("他の人が先に更新しました。開き直してからやり直してください。");
        }
        String name = validateName(details.name());
        Role role = requireRole(details.role());
        if (e.getEmployeeNo().equals(actingEmployeeNo) && role != Role.ADMIN) {
            throw new BusinessRuleException("自分自身のロールは、管理者から変えられません（管理者がいなくなるのを防ぐため）。");
        }
        WorkPattern pattern = selectablePattern(details.workPatternId(), e.getWorkPattern());
        Employee manager = selectableManager(details.managerId(), e);
        e.update(name, role, pattern, manager);
        e.assignDepartment(selectableDepartment(details.departmentId(), e.getDepartment()));
        // 入社日を変えないときは、範囲を検査しない（以前に登録した値で、ほかの項目の更新を止めない）
        if (!java.util.Objects.equals(e.getHiredOn(), details.hiredOn())) {
            e.assignHiredOn(validHiredOn(details.hiredOn()));
        }
        return employees.saveAndFlush(e);
    }

    /**
     * 入社日だけを登録・変更する（空にすれば、有給の管理の対象から外れる。付与済みの記録は変わらない）。
     *
     * @param employeeId 社員の主キー
     * @param hiredOn    入社日（なければ null）
     * @return 入社日を変えて、有効な付与の記録がある（付与の候補がずれうる）なら true
     * @throws BusinessRuleException 日付が範囲外のとき
     */
    public boolean setHiredOn(Long employeeId, LocalDate hiredOn) {
        Employee e = get(employeeId);
        boolean changed = e.getHiredOn() != null && !e.getHiredOn().equals(hiredOn);
        e.assignHiredOn(validHiredOn(hiredOn));
        return changed && hasActiveGrants(employeeId);
    }

    /**
     * 有効な付与の記録があるかを返す（入社日を変えると、付与の候補の基準日がずれるため、変えるときの注意に使う）。
     *
     * @param employeeId 社員の主キー
     * @return あれば true
     */
    @Transactional(readOnly = true)
    public boolean hasActiveGrants(Long employeeId) {
        return !grants.findActiveByEmployee(employeeId).isEmpty();
    }

    /**
     * 入社日の範囲を検査して返す（1950年から、1年先まで）。
     *
     * @param hiredOn 入社日（なければ null）
     * @return 検査した入社日
     * @throws BusinessRuleException 範囲外のとき
     */
    private LocalDate validHiredOn(LocalDate hiredOn) {
        if (hiredOn != null && (hiredOn.isBefore(EARLIEST_HIRED_ON)
                || hiredOn.isAfter(LocalDate.now(clock).plusYears(1)))) {
            throw new BusinessRuleException("入社日は、" + EARLIEST_HIRED_ON.getYear() + "年から、1年先までの日付にしてください。");
        }
        return hiredOn;
    }

    /**
     * パスワードを再設定する（管理者が、他の社員の初期パスワードを決め直す）。
     *
     * <p>自分自身のパスワードは、現在のパスワードの確認が要る「パスワード変更」から変える（ここでは断る）。
     *
     * @param id               主キー
     * @param rawPassword      新しいパスワード（平文）
     * @param actingEmployeeNo 操作している管理者の社員番号
     * @throws BusinessRuleException パスワードが規則に反するとき、自分自身が対象のとき、デモ社員のとき
     */
    public void resetPassword(Long id, String rawPassword, String actingEmployeeNo) {
        Employee e = get(id);
        requireNotDemo(e);
        if (e.getEmployeeNo().equals(actingEmployeeNo)) {
            throw new BusinessRuleException("自分のパスワードは、画面右上の「パスワード変更」から変えてください。");
        }
        validatePassword(rawPassword);
        e.changePasswordHash(passwordEncoder.encode(rawPassword));
    }

    /**
     * 有効・無効を切り替える。自分自身は無効にできない。
     *
     * @param id               主キー
     * @param active           有効にするなら true
     * @param actingEmployeeNo 操作している管理者の社員番号
     * @throws BusinessRuleException 自分自身を無効にしようとしたとき
     */
    public void setActive(Long id, boolean active, String actingEmployeeNo) {
        Employee e = get(id);
        requireNotDemo(e);
        if (!active && e.getEmployeeNo().equals(actingEmployeeNo)) {
            throw new BusinessRuleException("自分自身は無効にできません。");
        }
        e.setActive(active);
    }

    /**
     * パスワードの長さを検査する。
     *
     * @param rawPassword パスワード（平文）
     * @throws BusinessRuleException 長さ（文字数・バイト数）が規則に合わないとき
     */
    public static void validatePassword(String rawPassword) {
        if (rawPassword == null || rawPassword.length() < MIN_PASSWORD_LENGTH
                || rawPassword.length() > MAX_PASSWORD_LENGTH) {
            throw new BusinessRuleException("パスワードは" + MIN_PASSWORD_LENGTH + "〜" + MAX_PASSWORD_LENGTH
                    + "文字にしてください。");
        }
        if (rawPassword.getBytes(StandardCharsets.UTF_8).length > MAX_PASSWORD_BYTES) {
            throw new BusinessRuleException("パスワードが長すぎます（UTF-8 で" + MAX_PASSWORD_BYTES
                    + "バイト以内。日本語は1文字3バイトなので、24文字までです）。");
        }
    }

    /**
     * 社員番号がデモ社員のものか（{@code DEMO-} で始まるか）を返す。
     *
     * @param employeeNo 社員番号
     * @return デモ社員の番号なら true
     */
    public static boolean isDemoNo(String employeeNo) {
        return employeeNo != null && employeeNo.toUpperCase(Locale.ROOT).startsWith(DEMO_PREFIX);
    }

    /**
     * デモ社員でないことを確かめる（デモ社員は画面から変更できない。変更するとデモログインが壊れるため）。
     *
     * @param e 社員
     * @throws BusinessRuleException デモ社員のとき
     */
    private static void requireNotDemo(Employee e) {
        if (isDemoNo(e.getEmployeeNo())) {
            throw new BusinessRuleException("デモ社員は変更できません。");
        }
    }

    /**
     * 氏名を検査して、前後の空白を除いて返す。
     *
     * @param name 氏名
     * @return 空白を除いた氏名
     */
    private static String validateName(String name) {
        String trimmed = name == null ? "" : name.strip();
        if (trimmed.isEmpty() || trimmed.length() > MAX_NAME_LENGTH) {
            throw new BusinessRuleException("氏名は1〜" + MAX_NAME_LENGTH + "文字で入力してください。");
        }
        return trimmed;
    }

    /**
     * ロールが指定されていることを確かめる。
     *
     * @param role ロール
     * @return ロール
     */
    private static Role requireRole(Role role) {
        if (role == null) {
            throw new BusinessRuleException("ロールを選んでください。");
        }
        return role;
    }

    /**
     * 選ばれた部署を取り出す。無効な部署は、いまの所属のままのときだけ許す。
     *
     * @param id      選ばれた部署の主キー（なければ null）
     * @param current いまの所属（なければ null）
     * @return 部署（なければ null）
     * @throws BusinessRuleException 見つからないとき、無効な部署に変えようとしたとき
     */
    private Department selectableDepartment(Long id, Department current) {
        if (id == null) {
            return null;
        }
        Department d = departments.findById(id).orElseThrow(() -> new BusinessRuleException("部署が見つかりません。"));
        boolean unchanged = current != null && current.getId().equals(d.getId());
        if (!d.isActive() && !unchanged) {
            throw new BusinessRuleException("無効な部署は選べません。");
        }
        return d;
    }

    /**
     * 選べる勤務区分を返す（有効なもの。いま割り当て済みの勤務区分は、無効でもそのまま選べる）。
     *
     * @param id      勤務区分の主キー
     * @param current いま割り当てている勤務区分（新規なら null）
     * @return 勤務区分
     */
    private WorkPattern selectablePattern(Long id, WorkPattern current) {
        if (id == null) {
            throw new BusinessRuleException("勤務区分を選んでください。");
        }
        WorkPattern p = patterns.findById(id).orElseThrow(() -> new BusinessRuleException("勤務区分が見つかりません。"));
        boolean unchanged = current != null && current.getId().equals(p.getId());
        if (!p.isActive() && !unchanged) {
            throw new BusinessRuleException("無効な勤務区分は選べません。");
        }
        return p;
    }

    /**
     * 選べる上長を返す（有効な承認者か管理者で、本人以外）。
     *
     * @param managerId 上長の主キー（いなければ null）
     * @param self      本人（新規なら null）
     * @return 上長（いなければ null）
     */
    private Employee selectableManager(Long managerId, Employee self) {
        if (managerId == null) {
            return null;
        }
        Employee m = employees.findById(managerId).orElseThrow(() -> new BusinessRuleException("上長が見つかりません。"));
        if (self != null && self.getId().equals(m.getId())) {
            throw new BusinessRuleException("自分自身を上長にはできません。");
        }
        boolean unchanged = self != null && self.getManager() != null && self.getManager().getId().equals(m.getId());
        if (!m.isActive() && !unchanged) {
            throw new BusinessRuleException("無効な社員は上長に選べません。");
        }
        if (m.getRole() == Role.EMPLOYEE && !unchanged) {
            throw new BusinessRuleException("上長に選べるのは、ロールが承認者か管理者の社員だけです。");
        }
        return m;
    }
}
