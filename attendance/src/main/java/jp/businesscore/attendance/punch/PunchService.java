package jp.businesscore.attendance.punch;

import java.time.Clock;
import java.time.Instant;
import java.time.LocalDate;
import java.time.LocalDateTime;
import java.time.YearMonth;
import java.util.ArrayList;
import java.util.LinkedHashMap;
import java.util.List;
import java.util.Map;
import java.util.Optional;
import jp.businesscore.attendance.closing.ClosingGuard;
import jp.businesscore.attendance.common.BusinessRuleException;
import jp.businesscore.attendance.common.DbConstraints;
import jp.businesscore.attendance.common.NotFoundException;
import jp.businesscore.attendance.employee.Employee;
import jp.businesscore.attendance.employee.EmployeeRepository;
import org.springframework.dao.DataIntegrityViolationException;
import org.springframework.stereotype.Service;
import org.springframework.transaction.annotation.Transactional;

/**
 * 打刻（出勤・退勤）と、自分の勤務の記録の参照。
 *
 * <p>1日に複数組の出勤・退勤を持てる。ただし、勤務中（退勤していない）の記録は社員ごとに1つだけ。
 * 時刻は注入した {@link Clock}（日本時間）で決める。
 */
@Service
@Transactional
public class PunchService {

    /** 勤務の記録のリポジトリ。 */
    private final WorkSessionRepository sessions;

    /** 社員のリポジトリ。 */
    private final EmployeeRepository employees;

    /** 現在時刻を得る時計。 */
    private final Clock clock;

    /** 締めた月の変更を断る検査。 */
    private final ClosingGuard closingGuard;

    /**
     * サービスを作る。
     *
     * @param sessions  勤務の記録のリポジトリ
     * @param employees 社員のリポジトリ
     * @param clock     時計
     * @param closingGuard 締めた月の変更を断る検査
     */
    public PunchService(WorkSessionRepository sessions, EmployeeRepository employees, Clock clock,
                        ClosingGuard closingGuard) {
        this.sessions = sessions;
        this.employees = employees;
        this.clock = clock;
        this.closingGuard = closingGuard;
    }

    /**
     * 出勤を打刻する。
     *
     * @param employeeNo 社員番号（ログイン中の本人）
     * @return 記録
     * @throws BusinessRuleException すでに勤務中のとき（同時の二重押しも含む）、勤務日が締めた月のとき
     * @throws NotFoundException     社員がいないとき
     */
    public WorkSession clockIn(String employeeNo) {
        Employee e = employees.findByEmployeeNo(employeeNo)
                .orElseThrow(() -> new NotFoundException("社員が見つかりません: " + employeeNo));
        closingGuard.requireOpenAt(clock.instant());
        if (sessions.findByEmployee_EmployeeNoAndClockOutIsNull(employeeNo).isPresent()) {
            throw alreadyWorking();
        }
        Instant now = clock.instant();
        try {
            return sessions.saveAndFlush(new WorkSession(e, now.atZone(clock.getZone()).toLocalDate(), now));
        } catch (DataIntegrityViolationException ex) {
            if (DbConstraints.violated(ex, DbConstraints.SESSION_OVERLAP)) {
                throw new BusinessRuleException("他の勤務の記録と時間が重なっています。");
            }
            if (!DbConstraints.violated(ex, DbConstraints.ONE_OPEN_SESSION)) {
                throw ex;
            }
            // 確認のあとに同時に出勤が入った（部分一意索引が2つ目を拒否した）
            throw alreadyWorking();
        }
    }

    /**
     * 退勤を打刻する。
     *
     * @param employeeNo 社員番号（ログイン中の本人）
     * @return 記録
     * @throws BusinessRuleException 勤務中でないとき、出勤と同じ時刻のとき、勤務日が締めた月のとき
     */
    public WorkSession clockOut(String employeeNo) {
        WorkSession open = sessions.findByEmployee_EmployeeNoAndClockOutIsNull(employeeNo)
                .orElseThrow(() -> new BusinessRuleException("出勤していません。先に出勤を打刻してください。"));
        Instant now = clock.instant();
        closingGuard.requireOpenAt(open.getClockIn(), now);
        if (!now.isAfter(open.getClockIn())) {
            throw new BusinessRuleException("出勤と同じ時刻には退勤できません。少し待ってからやり直してください。");
        }
        open.clockOut(now);
        return open;
    }

    /**
     * 勤務中の記録を返す（日をまたいで勤務中の場合も含む）。
     *
     * @param employeeNo 社員番号
     * @return 勤務中の記録（なければ空）
     */
    @Transactional(readOnly = true)
    public Optional<PunchEntry> openEntry(String employeeNo) {
        return sessions.findByEmployee_EmployeeNoAndClockOutIsNull(employeeNo).map(this::toEntry);
    }

    /**
     * 今日（日本時間）出勤した分の記録を返す。
     *
     * @param employeeNo 社員番号
     * @return 今日の記録（記録がなければ、組が空の1日分）
     */
    @Transactional(readOnly = true)
    public PunchDay today(String employeeNo) {
        LocalDate today = LocalDate.now(clock);
        List<PunchEntry> entries = sessions
                .findByEmployee_EmployeeNoAndWorkDateBetweenOrderByClockIn(employeeNo, today, today).stream()
                .map(this::toEntry).toList();
        return new PunchDay(today, entries);
    }

    /**
     * 指定した月の記録を、日ごとにまとめて返す（記録のある日だけ、日付の順）。
     *
     * @param employeeNo 社員番号
     * @param month      月
     * @return 日ごとの記録
     */
    @Transactional(readOnly = true)
    public List<PunchDay> month(String employeeNo, YearMonth month) {
        Map<LocalDate, List<PunchEntry>> byDate = new LinkedHashMap<>();
        for (WorkSession s : sessions.findByEmployee_EmployeeNoAndWorkDateBetweenOrderByClockIn(
                employeeNo, month.atDay(1), month.atEndOfMonth())) {
            byDate.computeIfAbsent(s.getWorkDate(), d -> new ArrayList<>()).add(toEntry(s));
        }
        return byDate.entrySet().stream().map(e -> new PunchDay(e.getKey(), e.getValue())).toList();
    }

    /**
     * 記録を、日本時間の画面用の形にする。
     *
     * @param s 記録
     * @return 画面用の1組
     */
    private PunchEntry toEntry(WorkSession s) {
        return new PunchEntry(s.getId(), s.getWorkDate(), LocalDateTime.ofInstant(s.getClockIn(), clock.getZone()),
                s.getClockOut() == null ? null : LocalDateTime.ofInstant(s.getClockOut(), clock.getZone()));
    }

    /**
     * 「すでに出勤している」例外を作る。
     *
     * @return 例外
     */
    private static BusinessRuleException alreadyWorking() {
        return new BusinessRuleException("すでに出勤しています。退勤を打刻してください。");
    }
}
