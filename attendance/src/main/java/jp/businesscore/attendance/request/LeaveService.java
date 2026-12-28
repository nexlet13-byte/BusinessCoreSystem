package jp.businesscore.attendance.request;

import java.math.BigDecimal;
import java.time.Clock;
import java.time.LocalDate;
import java.time.ZoneId;
import java.time.temporal.ChronoUnit;
import java.util.HashMap;
import java.util.List;
import java.util.Map;
import java.util.Set;
import jp.businesscore.attendance.common.BusinessRuleException;
import jp.businesscore.attendance.common.NotFoundException;
import jp.businesscore.attendance.employee.Employee;
import jp.businesscore.attendance.employee.EmployeeRepository;
import jp.businesscore.attendance.labor.LaborAgreementService;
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

    /** 1件の休日労働にひもづけられる代休の日数の合計の上限（1日分）。 */
    static final BigDecimal COMPENSATORY_LIMIT = BigDecimal.ONE;

    /** 日付の表示の形式。 */
    private static final java.time.format.DateTimeFormatter DAY = java.time.format.DateTimeFormatter.ofPattern("yyyy/M/d");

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

    /** 設定（代休の期限）。 */
    private final LaborAgreementService labor;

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
     * @param labor          設定（代休の期限）
     * @param clock          時計
     */
    public LeaveService(RequestRepository requests, EmployeeRepository employees, WorkCalendar calendar,
                        WorkSessionRepository sessions, RequestService requestService, PaidLeaveService paidLeave,
                        LaborAgreementService labor, Clock clock) {
        this.requests = requests;
        this.employees = employees;
        this.calendar = calendar;
        this.sessions = sessions;
        this.requestService = requestService;
        this.paidLeave = paidLeave;
        this.labor = labor;
        this.clock = clock;
    }

    /**
     * 代休をひもづけられる休日労働の候補（画面の選択肢）。
     *
     * @param id            休日労働の申請の主キー
     * @param text          休日労働の内容の表示
     * @param remainingDays あと取れる日数
     * @param deadline      期限の日（期限なしなら null）
     */
    public record Candidate(Long id, String text, BigDecimal remainingDays, LocalDate deadline) {
    }

    /**
     * 代休をひもづけられる休日労働を、新しい順に返す（本人の、承認済みで取り消されておらず、申請中の取消がなく、
     * 代休の残りがあるもの。最大50件。使えないものを除いてから50件に絞る）。
     *
     * @param employeeNo 社員番号
     * @return 候補の一覧
     */
    @Transactional(readOnly = true)
    public List<Candidate> candidates(String employeeNo) {
        Employee applicant = employees.findByEmployeeNo(employeeNo)
                .orElseThrow(() -> new NotFoundException("社員が見つかりません: " + employeeNo));
        List<AttendanceRequest> works = requests.findCompensableHolidayWorks(applicant.getId(),
                org.springframework.data.domain.PageRequest.of(0, 50));
        if (works.isEmpty()) {
            return List.of();
        }
        List<Long> ids = works.stream().map(AttendanceRequest::getId).toList();
        Map<Long, BigDecimal> used = new HashMap<>();
        for (AttendanceRequest c : requests.findActiveCompensatories(ids)) {
            used.merge(c.getCompensatesRequestId(), c.getLeaveDays(), BigDecimal::add);
        }
        int months = labor.current().getCompensatoryDeadlineMonths();
        List<Candidate> result = new java.util.ArrayList<>();
        for (AttendanceRequest w : works) {
            BigDecimal remaining = COMPENSATORY_LIMIT.subtract(used.getOrDefault(w.getId(), BigDecimal.ZERO));
            LocalDate deadline = months == 0 ? null : w.getOvertimeDate().plusMonths(months);
            result.add(new Candidate(w.getId(), OvertimeService.overtimeText(w, clock.getZone()), remaining, deadline));
        }
        return result;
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
        return submit(employeeNo, kind, unit, start, end, reason, null);
    }

    /**
     * 休暇を申請する（代休は、代わりにする休日労働を指定する）。
     *
     * @param employeeNo    申請者の社員番号（ログイン中の本人）
     * @param kind          種類
     * @param unit          単位
     * @param start         期間の最初の日
     * @param end           期間の最後の日（半日は、なくてもよい。あれば最初の日と同じ）
     * @param reason        理由
     * @param compensatesId 代休が代わりにする休日労働の申請の主キー（代休だけ。代休以外は null）
     * @return 申請の主キー
     * @throws BusinessRuleException 入力が規則に反するとき、承認者がいないとき、年次有給休暇の残日数が足りないとき、
     *                               代休のひもづけが規則に反するとき
     */
    public Long submit(String employeeNo, LeaveKind kind, LeaveUnit unit, LocalDate start, LocalDate end,
                       String reason, Long compensatesId) {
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
        if (kind != LeaveKind.COMPENSATORY && compensatesId != null) {
            throw new BusinessRuleException("休日労働をひもづけられるのは、代休だけです。");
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
        if (kind == LeaveKind.COMPENSATORY) {
            requireCompensatoryLink(applicant, compensatesId, start, last, days);
            return requestService.submitNew(AttendanceRequest.compensatoryLeave(applicant, unit, start, last, days,
                    compensatesId, text, clock.instant()), applicant);
        }
        return requestService.submitNew(
                AttendanceRequest.leave(applicant, kind, unit, start, last, days, text, clock.instant()), applicant);
    }

    /**
     * 代休が代わりにする休日労働の検査（本人の、承認済みで取り消されていない休日労働であること、休日労働の日より後で
     * 期限の内であること、ひもづく代休の日数が合計1日を超えないこと）。休日労働の行をロックして読むので、同じ休日労働への
     * 同時の提出や、その休日労働の取消の提出と競合しない。
     *
     * @param applicant     申請者
     * @param compensatesId 休日労働の申請の主キー
     * @param start         代休の最初の日
     * @param last          代休の最後の日
     * @param days          代休の日数
     * @throws BusinessRuleException 規則に反するとき
     */
    private void requireCompensatoryLink(Employee applicant, Long compensatesId, LocalDate start, LocalDate last,
                                         BigDecimal days) {
        if (compensatesId == null) {
            throw new BusinessRuleException("代休は、どの休日労働の代わりかを選んでください。");
        }
        AttendanceRequest work = requests.findByIdForUpdate(compensatesId).orElse(null);
        // 他人の申請・休日労働でない申請は、存在しないのと同じ応答にする
        if (work == null || work.getType() != RequestType.OVERTIME || work.getOvertimeKind() != OvertimeKind.HOLIDAY
                || !work.getEmployee().getId().equals(applicant.getId())) {
            throw new BusinessRuleException("ひもづける休日労働が見つかりません。");
        }
        if (work.getStatus() != RequestStatus.APPROVED || work.getCancelledById() != null) {
            throw new BusinessRuleException("ひもづけられるのは、承認済みで、取り消されていない休日労働だけです。");
        }
        if (!requests.findPendingCancelTargetIds(Set.of(compensatesId)).isEmpty()) {
            throw new BusinessRuleException("この休日労働には、申請中の取消があります。");
        }
        LocalDate workDate = work.getOvertimeDate();
        // 日をまたぐ休日労働は、触れる最後の日（終了の直前の日。終了がちょうど 0:00 なら前の日）より後にする
        LocalDate workLastDay = work.getOvertimeEnd().minusNanos(1).atZone(clock.getZone()).toLocalDate();
        if (!start.isAfter(workLastDay)) {
            throw new BusinessRuleException("代休は、休日労働の最後の日（" + workLastDay.format(DAY) + "）より後の日で申請してください。");
        }
        int months = labor.current().getCompensatoryDeadlineMonths();
        if (months > 0 && last.isAfter(workDate.plusMonths(months))) {
            throw new BusinessRuleException("代休の期限を過ぎています（休日労働の日から" + months + "か月以内、"
                    + workDate.plusMonths(months).format(DAY) + "まで）。");
        }
        BigDecimal used = requests.sumActiveCompensatoryDays(compensatesId);
        if (used.add(days).compareTo(COMPENSATORY_LIMIT) > 0) {
            throw new BusinessRuleException("この休日労働に取れる代休は、あと"
                    + COMPENSATORY_LIMIT.subtract(used).stripTrailingZeros().toPlainString() + "日分です（申請は"
                    + days.stripTrailingZeros().toPlainString() + "日）。");
        }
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
