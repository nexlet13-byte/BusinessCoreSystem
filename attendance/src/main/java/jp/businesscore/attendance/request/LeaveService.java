package jp.businesscore.attendance.request;

import java.math.BigDecimal;
import java.time.Clock;
import java.time.DayOfWeek;
import java.time.LocalDate;
import java.time.temporal.ChronoUnit;
import java.util.HashSet;
import java.util.List;
import java.util.Set;
import jp.businesscore.attendance.common.BusinessRuleException;
import jp.businesscore.attendance.common.NotFoundException;
import jp.businesscore.attendance.employee.Employee;
import jp.businesscore.attendance.employee.EmployeeRepository;
import jp.businesscore.attendance.holiday.CompanyHoliday;
import jp.businesscore.attendance.holiday.CompanyHolidayRepository;
import jp.businesscore.attendance.punch.WorkSessionRepository;
import jp.businesscore.attendance.workpattern.WorkPattern;
import org.springframework.stereotype.Service;
import org.springframework.transaction.annotation.Transactional;

/**
 * 休暇の申請と、確定した休暇の取消の申請（J3c-1）。入力の検査と日数の数え方をここに持ち、
 * 提出の後半（承認ルートの写し、履歴、最初の段）は {@link RequestService#submitNew} に任せる。
 *
 * <p>休暇は、最後の段の承認で確定する。確定した申請そのものが休暇の記録で、別の記録は作らない。
 * 取り消すときは、本人が取消の申請を出し、休暇と同じ承認ルートで承認される。
 */
@Service
@Transactional
public class LeaveService {

    /** 1回の申請の期間の最大（暦日）。確認せずに置いた初期値。 */
    public static final int MAX_PERIOD_DAYS = 31;

    /** 何日前まで申請できるか（日数）。確認せずに置いた初期値（打刻の修正と同じ）。 */
    public static final int MAX_PAST_DAYS = 366;

    /** 何日先まで申請できるか（日数）。確認せずに置いた初期値。 */
    public static final int MAX_FUTURE_DAYS = 366;

    /** 申請のリポジトリ。 */
    private final RequestRepository requests;

    /** 社員のリポジトリ。 */
    private final EmployeeRepository employees;

    /** 会社の休日のリポジトリ。 */
    private final CompanyHolidayRepository holidays;

    /** 勤務の記録のリポジトリ。 */
    private final WorkSessionRepository sessions;

    /** 申請のサービス（提出の後半を使う）。 */
    private final RequestService requestService;

    /** 時計。 */
    private final Clock clock;

    /**
     * サービスを作る。
     *
     * @param requests       申請のリポジトリ
     * @param employees      社員のリポジトリ
     * @param holidays       会社の休日のリポジトリ
     * @param sessions       勤務の記録のリポジトリ
     * @param requestService 申請のサービス
     * @param clock          時計
     */
    public LeaveService(RequestRepository requests, EmployeeRepository employees, CompanyHolidayRepository holidays,
                        WorkSessionRepository sessions, RequestService requestService, Clock clock) {
        this.requests = requests;
        this.employees = employees;
        this.holidays = holidays;
        this.sessions = sessions;
        this.requestService = requestService;
        this.clock = clock;
    }

    /**
     * 休暇を申請する。
     *
     * @param employeeNo 申請者の社員番号（ログイン中の本人）
     * @param kind       種類
     * @param unit       単位
     * @param start      期間の最初の日
     * @param end        期間の最後の日（半日は、なくてもよい。あれば最初の日と同じ）
     * @param reason     理由
     * @return 申請の主キー
     * @throws BusinessRuleException 入力が規則に反するとき、承認者がいないとき
     */
    public Long submit(String employeeNo, LeaveKind kind, LeaveUnit unit, LocalDate start, LocalDate end,
                       String reason) {
        Employee applicant = employees.findByEmployeeNo(employeeNo)
                .orElseThrow(() -> new NotFoundException("社員が見つかりません: " + employeeNo));
        if (kind == null) {
            throw new BusinessRuleException("休暇の種類を選んでください。");
        }
        if (unit == null) {
            throw new BusinessRuleException("単位（全日・午前休・午後休）を選んでください。");
        }
        if (start == null) {
            throw new BusinessRuleException("開始日を入力してください。");
        }
        String text = RequestService.requireText(reason, "理由");
        LocalDate last = end == null ? start : end;
        if (unit.isHalf() && !last.equals(start)) {
            throw new BusinessRuleException("午前休・午後休は、1日だけ申請できます。");
        }
        validatePeriod(start, last);
        Set<LocalDate> workDays = workDays(applicant, start, last);
        if (workDays.isEmpty()) {
            throw new BusinessRuleException("期間に勤務日がありません（休日だけの期間は申請できません）。");
        }
        if (unit.isHalf() && !workDays.contains(start)) {
            throw new BusinessRuleException("その日は休日なので、半日の休暇は申請できません。");
        }
        requireNoOverlap(applicant, unit, start, last);
        if (unit == LeaveUnit.FULL && sessions.existsByEmployee_EmployeeNoAndWorkDateBetween(employeeNo, start, last)) {
            throw new BusinessRuleException("全日の休暇の期間に、打刻の記録がある日があります。日付を見直すか、半日の休暇にしてください。");
        }
        BigDecimal days = unit.isHalf() ? new BigDecimal("0.5") : BigDecimal.valueOf(workDays.size());
        return requestService.submitNew(
                AttendanceRequest.leave(applicant, kind, unit, start, last, days, text, clock.instant()), applicant);
    }

    /**
     * 確定した休暇の取消を申請する（休暇と同じ承認ルート）。
     *
     * @param employeeNo 申請者の社員番号（休暇の本人）
     * @param leaveId    取り消す休暇の申請の主キー
     * @param reason     理由
     * @return 取消の申請の主キー
     * @throws BusinessRuleException 本人の確定した休暇でないとき、すでに取り消されているとき、申請中の取消があるとき
     */
    public Long submitCancel(String employeeNo, Long leaveId, String reason) {
        Employee applicant = employees.findByEmployeeNo(employeeNo)
                .orElseThrow(() -> new NotFoundException("社員が見つかりません: " + employeeNo));
        AttendanceRequest target = leaveId == null ? null : requests.findById(leaveId).orElse(null);
        // 他人の休暇・休暇でない申請は、存在しないのと同じ応答にする
        if (target == null || target.getType() != RequestType.LEAVE
                || !target.getEmployee().getId().equals(applicant.getId())) {
            throw new BusinessRuleException("取り消す休暇が見つかりません。");
        }
        if (target.getStatus() != RequestStatus.APPROVED) {
            throw new BusinessRuleException("取り消せるのは、承認済みの休暇だけです。申請中の休暇は取り下げてください。");
        }
        if (target.getCancelledById() != null) {
            throw new BusinessRuleException("この休暇は、すでに取り消されています。");
        }
        if (!requests.findPendingCancelTargetIds(Set.of(leaveId)).isEmpty()) {
            throw new BusinessRuleException("この休暇には、申請中の取消があります。");
        }
        String text = RequestService.requireText(reason, "理由");
        return requestService.submitNew(AttendanceRequest.leaveCancel(applicant, target, text, clock.instant()),
                applicant);
    }

    /**
     * 期間の日数を検査する（開始≦終了、長さ、過去・将来の限度）。
     *
     * @param start 最初の日
     * @param end   最後の日
     */
    private void validatePeriod(LocalDate start, LocalDate end) {
        if (end.isBefore(start)) {
            throw new BusinessRuleException("終了日は開始日以後にしてください。");
        }
        LocalDate today = LocalDate.now(clock);
        if (start.isBefore(today.minusDays(MAX_PAST_DAYS))) {
            throw new BusinessRuleException("休暇の日付は、" + MAX_PAST_DAYS + "日前より後にしてください。");
        }
        if (end.isAfter(today.plusDays(MAX_FUTURE_DAYS))) {
            throw new BusinessRuleException("休暇の日付は、" + MAX_FUTURE_DAYS + "日先までにしてください。");
        }
        if (ChronoUnit.DAYS.between(start, end) + 1 > MAX_PERIOD_DAYS) {
            throw new BusinessRuleException("1回の申請は、" + MAX_PERIOD_DAYS + "日までです。");
        }
    }

    /**
     * 期間のうち、社員の勤務日（所定休日・法定休日の曜日と、会社の休日を除いた日）を返す。
     *
     * @param employee 社員（勤務区分を持つ）
     * @param start    最初の日
     * @param end      最後の日
     * @return 勤務日の集合
     */
    Set<LocalDate> workDays(Employee employee, LocalDate start, LocalDate end) {
        WorkPattern pattern = employee.getWorkPattern();
        Set<DayOfWeek> off = new HashSet<>(pattern.getScheduledOffDays());
        if (pattern.getLegalHolidayDay() != null) {
            off.add(pattern.getLegalHolidayDay());
        }
        Set<LocalDate> companyHolidays = new HashSet<>();
        for (CompanyHoliday h : holidays.findByHolidayDateBetweenOrderByHolidayDate(start, end)) {
            companyHolidays.add(h.getHolidayDate());
        }
        Set<LocalDate> result = new HashSet<>();
        for (LocalDate d = start; !d.isAfter(end); d = d.plusDays(1)) {
            if (!off.contains(d.getDayOfWeek()) && !companyHolidays.contains(d)) {
                result.add(d);
            }
        }
        return result;
    }

    /**
     * 本人の、申請中か承認済み（取り消されていない）の休暇と重ならないことを確かめる。
     * 午前休と午後休は、同じ日に取れる（半日の枠で重なりを見る）。
     *
     * @param applicant 申請者
     * @param unit      単位
     * @param start     最初の日
     * @param end       最後の日
     */
    private void requireNoOverlap(Employee applicant, LeaveUnit unit, LocalDate start, LocalDate end) {
        long newFrom = slotFrom(unit, start);
        long newTo = slotTo(unit, end);
        List<AttendanceRequest> existing = requests.findActiveLeavesBetween(applicant.getId(), start, end);
        for (AttendanceRequest r : existing) {
            long from = slotFrom(r.getLeaveUnit(), r.getLeaveStart());
            long to = slotTo(r.getLeaveUnit(), r.getLeaveEnd());
            if (from < newTo && newFrom < to) {
                throw new BusinessRuleException("申請中か承認済みの休暇と、期間が重なっています（" + RequestService.leaveText(r)
                        + "）。");
            }
        }
    }

    /**
     * 休暇の枠の始まり（半日を1枠として数える。1日 = 2枠）。
     *
     * @param unit  単位
     * @param start 最初の日
     * @return 枠の番号（含む）
     */
    private static long slotFrom(LeaveUnit unit, LocalDate start) {
        long base = start.toEpochDay() * 2;
        return unit == LeaveUnit.PM ? base + 1 : base;
    }

    /**
     * 休暇の枠の終わり（含まない）。
     *
     * @param unit 単位
     * @param end  最後の日
     * @return 枠の番号（含まない）
     */
    private static long slotTo(LeaveUnit unit, LocalDate end) {
        long base = end.toEpochDay() * 2;
        return unit == LeaveUnit.AM ? base + 1 : base + 2;
    }
}
