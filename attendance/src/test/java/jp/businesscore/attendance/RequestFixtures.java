package jp.businesscore.attendance;

import java.time.Instant;
import java.time.LocalDateTime;
import java.time.YearMonth;
import java.util.List;
import jp.businesscore.attendance.employee.Employee;
import jp.businesscore.attendance.employee.EmployeeRepository;
import jp.businesscore.attendance.employee.EmployeeService;
import jp.businesscore.attendance.employee.Role;
import jp.businesscore.attendance.punch.PunchDay;
import jp.businesscore.attendance.punch.PunchService;
import jp.businesscore.attendance.workpattern.WorkPattern;
import jp.businesscore.attendance.workpattern.WorkPatternRepository;

/** 申請のテストで使う、社員・勤務の記録・時刻を作る補助。 */
final class RequestFixtures {

    /** 社員のサービス。 */
    private final EmployeeService employeeService;

    /** 社員のリポジトリ。 */
    private final EmployeeRepository employees;

    /** 勤務区分のリポジトリ。 */
    private final WorkPatternRepository patterns;

    /** 打刻のサービス。 */
    private final PunchService punch;

    /** 動かせる時計。 */
    private final MutableClock clock;

    /**
     * 補助を作る。
     *
     * @param employeeService 社員のサービス
     * @param employees       社員のリポジトリ
     * @param patterns        勤務区分のリポジトリ
     * @param punch           打刻のサービス
     * @param clock           動かせる時計
     */
    RequestFixtures(EmployeeService employeeService, EmployeeRepository employees, WorkPatternRepository patterns,
                    PunchService punch, MutableClock clock) {
        this.employeeService = employeeService;
        this.employees = employees;
        this.patterns = patterns;
        this.punch = punch;
        this.clock = clock;
    }

    /**
     * 社員を登録する。
     *
     * @param role    ロール
     * @param manager 上長（なければ null）
     * @return 社員
     */
    Employee employee(Role role, Employee manager) {
        Long patternId = patterns.findByName(WorkPattern.DEFAULT_NAME).orElseThrow().getId();
        return employeeService.register(TestSupport.uniqueEmployeeNo(),
                new EmployeeService.Details("試験 " + role.getLabel(), role, patternId,
                        manager == null ? null : manager.getId()), "password-1");
    }

    /**
     * 退勤済みの勤務の記録を作る（時計を動かして打刻する。終わったら時計は退勤の時刻）。
     *
     * @param employeeNo 社員番号
     * @param in         出勤（日本時間）
     * @param out        退勤（日本時間）
     * @return 記録の主キー
     */
    Long closedSession(String employeeNo, LocalDateTime in, LocalDateTime out) {
        setClock(in);
        punch.clockIn(employeeNo);
        setClock(out);
        punch.clockOut(employeeNo);
        List<PunchDay> days = punch.month(employeeNo, YearMonth.from(in));
        return days.stream().filter(d -> d.date().equals(in.toLocalDate())).findFirst().orElseThrow()
                .entries().stream().filter(e -> e.in().equals(in)).findFirst().orElseThrow().sessionId();
    }

    /**
     * 時計を合わせる。
     *
     * @param t 日本時間の日時
     */
    void setClock(LocalDateTime t) {
        clock.set(t.getYear(), t.getMonthValue(), t.getDayOfMonth(), t.getHour(), t.getMinute());
    }

    /**
     * 日本時間の日時を時刻にする。
     *
     * @param t 日本時間の日時
     * @return 時刻
     */
    static Instant jst(LocalDateTime t) {
        return t.atZone(MutableClock.TOKYO).toInstant();
    }

    /**
     * 社員を、いまの状態で読み直す。
     *
     * @param e 社員
     * @return 読み直した社員
     */
    Employee reload(Employee e) {
        return employees.findById(e.getId()).orElseThrow();
    }
}
