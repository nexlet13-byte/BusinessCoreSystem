package jp.businesscore.attendance.request;

import java.math.BigDecimal;
import java.time.Clock;
import java.time.LocalDate;
import java.time.ZoneId;
import java.time.temporal.ChronoUnit;
import java.util.List;
import java.util.Set;
import jp.businesscore.attendance.common.BusinessRuleException;
import jp.businesscore.attendance.common.NotFoundException;
import jp.businesscore.attendance.employee.Employee;
import jp.businesscore.attendance.employee.EmployeeRepository;
import jp.businesscore.attendance.paidleave.PaidLeaveService;
import jp.businesscore.attendance.punch.WorkSessionRepository;
import org.springframework.stereotype.Service;
import org.springframework.transaction.annotation.Transactional;

/**
 * 休暇の申請（J3c-1）。入力の検査と日数の数え方をここに持ち、
 * 提出の後半（承認ルートの写し、履歴、最初の段）は {@link RequestService#submitNew} に任せる。
 *
 * <p>休暇は、最後の段の承認で確定する。確定した申請そのものが休暇の記録で、別の記録は作らない。
 * 取り消すときは、本人が取消の申請を出し（{@link CancelService}）、休暇と同じ承認ルートで承認される。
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

    /** 勤務日の判定。 */
    private final WorkCalendar calendar;

    /** 勤務の記録のリポジトリ。 */
    private final WorkSessionRepository sessions;

    /** 申請のサービス（提出の後半を使う）。 */
    private final RequestService requestService;

    /** 年次有給休暇の付与・残日数（残日数の検査に使う）。 */
    private final PaidLeaveService paidLeave;

    /** 時計。 */
    private final Clock clock;

    /**
     * サービスを作る。
     *
     * @param requests       申請のリポジトリ
     * @param employees      社員のリポジトリ
     * @param calendar       勤務日の判定
     * @param sessions       勤務の記録のリポジトリ
     * @param requestService 申請のサービス
     * @param paidLeave      年次有給休暇の付与・残日数
     * @param clock          時計
     */
    public LeaveService(RequestRepository requests, EmployeeRepository employees, WorkCalendar calendar,
                        WorkSessionRepository sessions, RequestService requestService, PaidLeaveService paidLeave,
                        Clock clock) {
        this.requests = requests;
        this.employees = employees;
        this.calendar = calendar;
        this.sessions = sessions;
        this.requestService = requestService;
        this.paidLeave = paidLeave;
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
     * @throws BusinessRuleException 入力が規則に反するとき、承認者がいないとき、年次有給休暇の残日数が足りないとき
     */
    public Long submit(String employeeNo, LeaveKind kind, LeaveUnit unit, LocalDate start, LocalDate end,
                       String reason) {
        // 同じ社員の時間外・休日労働の提出と直列にする（種類をまたぐ矛盾の検査が、同時の提出ですり抜けないように）
        employees.lockByEmployeeNo(employeeNo)
                .orElseThrow(() -> new NotFoundException("社員が見つかりません: " + employeeNo));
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
        Set<LocalDate> workDays = calendar.workDays(applicant, start, last);
        if (workDays.isEmpty()) {
            // 半日は1日だけなので、その日が休日のときもここで断る
            throw new BusinessRuleException("期間に勤務日がありません（休日だけの期間は申請できません）。");
        }
        requireNoOverlap(applicant, unit, start, last);
        if (unit == LeaveUnit.FULL && sessions.existsByEmployee_EmployeeNoAndWorkDateIn(employeeNo, workDays)) {
            throw new BusinessRuleException("全日の休暇の勤務日に、打刻の記録がある日があります。日付を見直すか、半日の休暇にしてください。");
        }
        if (unit == LeaveUnit.FULL && touchesOvertime(applicant, start, last, workDays)) {
            throw new BusinessRuleException("全日の休暇の勤務日に、申請中か承認済みの時間外・休日労働があります。日付を見直すか、半日の休暇にしてください。");
        }
        BigDecimal days = BigDecimal.valueOf(workDays.size()).multiply(unit.getDaysPerDay());
        if (kind == LeaveKind.PAID) {
            // 入社日が登録された社員は、年次有給休暇の残日数を超えて申請できない（社員の行のロックの後なので、同時の申請でも二重に使えない）
            paidLeave.requireEnough(applicant, start, days);
        }
        return requestService.submitNew(
                AttendanceRequest.leave(applicant, kind, unit, start, last, days, text, clock.instant()), applicant);
    }

    /**
     * 期間の勤務日に、申請中か承認済みの時間外・休日労働の時間帯が触れているかを返す
     * （日をまたぐ時間外の翌日側も含む。日数に数えない休日に触れるだけなら、触れていないとみなす）。
     *
     * @param applicant 申請者
     * @param start     期間の最初の日
     * @param last      期間の最後の日
     * @param workDays  期間の勤務日
     * @return 触れていれば true
     */
    private boolean touchesOvertime(Employee applicant, LocalDate start, LocalDate last, Set<LocalDate> workDays) {
        ZoneId zone = clock.getZone();
        return requests.findActiveOvertimesBetween(applicant.getId(), start.atStartOfDay(zone).toInstant(),
                last.plusDays(1).atStartOfDay(zone).toInstant()).stream()
                .anyMatch(o -> OvertimeService.touchesAny(o, workDays, zone));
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
            throw new BusinessRuleException("休暇の日付は、" + MAX_PAST_DAYS + "日前以後にしてください。");
        }
        if (end.isAfter(today.plusDays(MAX_FUTURE_DAYS))) {
            throw new BusinessRuleException("休暇の日付は、" + MAX_FUTURE_DAYS + "日先までにしてください。");
        }
        if (ChronoUnit.DAYS.between(start, end) + 1 > MAX_PERIOD_DAYS) {
            throw new BusinessRuleException("1回の申請は、" + MAX_PERIOD_DAYS + "日までです。");
        }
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
