package jp.businesscore.attendance.request;

import java.time.Clock;
import java.time.Duration;
import java.time.Instant;
import java.time.LocalDate;
import java.time.LocalTime;
import java.time.ZoneId;
import java.time.format.DateTimeFormatter;
import java.util.List;
import java.util.Set;
import jp.businesscore.attendance.common.BusinessRuleException;
import jp.businesscore.attendance.common.NotFoundException;
import jp.businesscore.attendance.employee.Employee;
import jp.businesscore.attendance.employee.EmployeeRepository;
import jp.businesscore.attendance.workpattern.WorkPattern;
import org.springframework.stereotype.Service;
import org.springframework.transaction.annotation.Transactional;

/**
 * 時間外・休日労働の申請（J3c-2）。入力の検査と時間の数え方をここに持ち、提出の後半（承認ルートの写し、履歴、
 * 最初の段）は {@link RequestService#submitNew} に任せる。
 *
 * <p>事前か事後かは、提出した時点で決まる（開始がまだ先なら事前、すでに過ぎていれば事後）。確定した申請そのものが
 * 記録で、取り消すときは {@link CancelService} で取消の申請を出す。割増の区分や上限は、ここでは扱わない（J4）。
 */
@Service
@Transactional
public class OvertimeService {

    /** 1回の申請の時間の最大（分）。確認せずに置いた初期値。 */
    public static final int MAX_MINUTES = 720;

    /** 申請のリポジトリ。 */
    private final RequestRepository requests;

    /** 社員のリポジトリ。 */
    private final EmployeeRepository employees;

    /** 勤務日の判定。 */
    private final WorkCalendar calendar;

    /** 申請のサービス（提出の後半を使う）。 */
    private final RequestService requestService;

    /** 時計。 */
    private final Clock clock;

    /**
     * サービスを作る。
     *
     * @param requests       申請のリポジトリ
     * @param employees      社員のリポジトリ
     * @param calendar       勤務日の判定
     * @param requestService 申請のサービス
     * @param clock          時計
     */
    public OvertimeService(RequestRepository requests, EmployeeRepository employees, WorkCalendar calendar,
                           RequestService requestService, Clock clock) {
        this.requests = requests;
        this.employees = employees;
        this.calendar = calendar;
        this.requestService = requestService;
        this.clock = clock;
    }

    /**
     * 時間外・休日労働を申請する。
     *
     * @param employeeNo 申請者の社員番号（ログイン中の本人）
     * @param kind       種類
     * @param date       勤務日（開始の日）
     * @param start      開始の時刻（日本時間）
     * @param end        終了の時刻（日本時間。開始以前なら翌日）
     * @param reason     理由
     * @return 申請の主キー
     * @throws BusinessRuleException 入力が規則に反するとき、承認者がいないとき
     */
    public Long submit(String employeeNo, OvertimeKind kind, LocalDate date, LocalTime start, LocalTime end,
                       String reason) {
        // 同じ社員の休暇の提出と直列にする（種類をまたぐ矛盾の検査が、同時の提出ですり抜けないように）
        employees.lockByEmployeeNo(employeeNo)
                .orElseThrow(() -> new NotFoundException("社員が見つかりません: " + employeeNo));
        Employee applicant = employees.findByEmployeeNo(employeeNo)
                .orElseThrow(() -> new NotFoundException("社員が見つかりません: " + employeeNo));
        if (kind == null) {
            throw new BusinessRuleException("種類（時間外・休日労働）を選んでください。");
        }
        if (date == null) {
            throw new BusinessRuleException("日付を入力してください。");
        }
        if (start == null || end == null) {
            throw new BusinessRuleException("開始と終了の時刻を入力してください。");
        }
        if (start.getSecond() != 0 || start.getNano() != 0 || end.getSecond() != 0 || end.getNano() != 0) {
            throw new BusinessRuleException("時刻は、分までで入力してください。");
        }
        String text = RequestService.requireText(reason, "理由");
        Instant now = clock.instant();
        LocalDate today = LocalDate.now(clock);
        if (date.isBefore(today.minusDays(LeaveService.MAX_PAST_DAYS))) {
            throw new BusinessRuleException("日付は、" + LeaveService.MAX_PAST_DAYS + "日前以後にしてください。");
        }
        if (date.isAfter(today.plusDays(LeaveService.MAX_FUTURE_DAYS))) {
            throw new BusinessRuleException("日付は、" + LeaveService.MAX_FUTURE_DAYS + "日先までにしてください。");
        }
        ZoneId zone = clock.getZone();
        LocalDate endDate = end.isAfter(start) ? date : date.plusDays(1);
        Instant from = date.atTime(start).atZone(zone).toInstant();
        Instant to = endDate.atTime(end).atZone(zone).toInstant();
        long minutes = Duration.between(from, to).toMinutes();
        if (minutes > MAX_MINUTES) {
            throw new BusinessRuleException("1回の申請は、" + MAX_MINUTES / 60 + "時間までです（終了が開始以前なら、翌日の時刻になります）。");
        }
        boolean workDay = calendar.isWorkDay(applicant, date);
        if (kind == OvertimeKind.OVERTIME && !workDay) {
            throw new BusinessRuleException("時間外は、勤務日にだけ申請できます。休日の労働は「休日労働」で申請してください。");
        }
        if (kind == OvertimeKind.HOLIDAY && workDay) {
            throw new BusinessRuleException("休日労働は、休日にだけ申請できます。勤務日の労働は「時間外」で申請してください。");
        }
        List<AttendanceRequest> overlapping = requests.findActiveOvertimesBetween(applicant.getId(), from, to);
        if (!overlapping.isEmpty()) {
            throw new BusinessRuleException("申請中か承認済みの時間外・休日労働と、時間が重なっています（"
                    + overtimeText(overlapping.get(0), zone) + "）。");
        }
        // 時間帯が触れる日のうち勤務日に、有効な全日の休暇があれば断る（日数に数えない休日は問わない）。
        // 終了がちょうど 0:00 のときは、終了の直前の瞬間の日までを触れる日とする
        LocalDate lastDay = to.minusNanos(1).atZone(zone).toLocalDate();
        Set<LocalDate> touchedWorkDays = calendar.workDays(applicant, date, lastDay);
        // 時間外は、所定の勤務時間の前か後でなければならない（勤務時間内の「時間外」は断る）。休日労働は所定の時間がない
        if (kind == OvertimeKind.OVERTIME) {
            WorkPattern pattern = applicant.getWorkPattern();
            if (overlapsScheduled(pattern, touchedWorkDays, from, to, zone)) {
                throw new BusinessRuleException("所定の勤務時間（" + pattern.getStartTime() + "〜" + pattern.getEndTime()
                        + "）と重なっています。所定の時間の前か後の時間で申請してください。");
            }
        }
        boolean fullDayLeave = !touchedWorkDays.isEmpty()
                && requests.findActiveLeavesBetween(applicant.getId(), date, lastDay).stream()
                .anyMatch(l -> l.getLeaveUnit() == LeaveUnit.FULL && touchedWorkDays.stream()
                        .anyMatch(d -> !d.isBefore(l.getLeaveStart()) && !d.isAfter(l.getLeaveEnd())));
        if (fullDayLeave) {
            throw new BusinessRuleException("その日は、申請中か承認済みの全日の休暇があります。");
        }
        OvertimeTiming timing = from.isAfter(now) ? OvertimeTiming.PRIOR : OvertimeTiming.AFTER;
        return requestService.submitNew(AttendanceRequest.overtime(applicant, kind, date, from, to, (int) minutes,
                timing, text, now), applicant);
    }

    /**
     * 時間帯が、勤務日の所定の勤務時間（始業〜終業。勤務区分のいまの値）と重なるかを返す。接するだけ
     * （終業ちょうどの開始、始業ちょうどの終了）は重ならない。
     *
     * @param pattern  勤務区分
     * @param workDays 時間帯が触れる日のうち勤務日
     * @param from     時間帯の開始
     * @param to       時間帯の終了
     * @param zone     日付を数える時間帯（日本時間）
     * @return 重なれば true
     */
    static boolean overlapsScheduled(WorkPattern pattern, Set<LocalDate> workDays, Instant from, Instant to,
                                     ZoneId zone) {
        for (LocalDate d : workDays) {
            Instant open = d.atTime(pattern.getStartTime()).atZone(zone).toInstant();
            Instant close = d.atTime(pattern.getEndTime()).atZone(zone).toInstant();
            if (from.isBefore(close) && open.isBefore(to)) {
                return true;
            }
        }
        return false;
    }

    /**
     * 時間外・休日労働の時間帯が触れる日のどれかが、指定の日の集合に入るかを返す。終了がちょうど 0:00 のときは、
     * 終了の直前の瞬間の日までを触れる日とする。
     *
     * @param r    時間外・休日労働の申請
     * @param days 日の集合
     * @param zone 日付を数える時間帯（日本時間）
     * @return 触れていれば true
     */
    static boolean touchesAny(AttendanceRequest r, Set<LocalDate> days, ZoneId zone) {
        LocalDate first = r.getOvertimeStart().atZone(zone).toLocalDate();
        LocalDate last = r.getOvertimeEnd().minusNanos(1).atZone(zone).toLocalDate();
        for (LocalDate d = first; !d.isAfter(last); d = d.plusDays(1)) {
            if (days.contains(d)) {
                return true;
            }
        }
        return false;
    }

    /**
     * 時間外・休日労働の内容の表示（例：「時間外 2027/2/8 18:00〜21:00（3時間・事前）」）。
     * 終了が翌日のときは、終了の時刻の前に「翌」を付ける。
     *
     * @param r    時間外・休日労働の申請
     * @param zone 表示する時刻の時間帯（日本時間）
     * @return 表示
     */
    static String overtimeText(AttendanceRequest r, ZoneId zone) {
        DateTimeFormatter day = DateTimeFormatter.ofPattern("yyyy/M/d");
        DateTimeFormatter time = DateTimeFormatter.ofPattern("HH:mm");
        LocalDate startDay = r.getOvertimeStart().atZone(zone).toLocalDate();
        LocalDate endDay = r.getOvertimeEnd().atZone(zone).toLocalDate();
        String endText = (endDay.equals(startDay) ? "" : "翌") + r.getOvertimeEnd().atZone(zone).format(time);
        int minutes = r.getOvertimeMinutes();
        String length = minutes % 60 == 0 ? minutes / 60 + "時間"
                : minutes < 60 ? minutes + "分" : minutes / 60 + "時間" + minutes % 60 + "分";
        return r.getOvertimeKind().getLabel() + " " + r.getOvertimeDate().format(day) + " "
                + r.getOvertimeStart().atZone(zone).format(time) + "〜" + endText + "（" + length + "・"
                + r.getOvertimeTiming().getLabel() + "）";
    }
}
