package jp.businesscore.attendance.closing;

import java.time.Clock;
import java.time.Instant;
import java.time.LocalTime;
import java.time.YearMonth;
import java.time.ZoneId;
import java.util.List;
import java.util.Map;
import java.util.Optional;
import jp.businesscore.attendance.common.BusinessRuleException;
import jp.businesscore.attendance.common.DbConstraints;
import jp.businesscore.attendance.common.NotFoundException;
import jp.businesscore.attendance.employee.Employee;
import jp.businesscore.attendance.employee.EmployeeRepository;
import jp.businesscore.attendance.labor.LaborAgreementService;
import jp.businesscore.attendance.payroll.PayrollRunRepository;
import jp.businesscore.attendance.payroll.PayrollStatus;
import jp.businesscore.attendance.punch.WorkSession;
import jp.businesscore.attendance.punch.WorkSessionRepository;
import jp.businesscore.attendance.punch.WorkSessionRevision;
import jp.businesscore.attendance.punch.WorkSessionRevisionRepository;
import jp.businesscore.attendance.request.RequestService;
import jp.businesscore.attendance.request.RequestRepository;
import jp.businesscore.attendance.summary.EmployeeSummary;
import jp.businesscore.attendance.summary.SummaryService;
import org.springframework.dao.DataIntegrityViolationException;
import org.springframework.stereotype.Service;
import org.springframework.transaction.annotation.Transactional;

/**
 * 月の締めと再開（管理者の画面だけから呼ぶ）。
 *
 * <p>締めは、終わった月だけができる。締めると、その月の社員ごとの集計を確定値として保存し、その月の記録・申請の
 * 変更は {@link ClosingGuard} が断る。再開は理由を残し、履歴は行として残る。締める・再開するときは排他ロックを取り、
 * 打刻・申請の変更（共有ロック）と同時に進まない。
 */
@Service
@Transactional
public class MonthClosingService {

    /** メモ・理由の最大の長さ。 */
    public static final int MAX_TEXT_LENGTH = 200;

    /** 締めのリポジトリ。 */
    private final MonthClosingRepository closings;

    /** 確定値のリポジトリ。 */
    private final MonthClosingTotalsRepository totals;

    /** 勤務の記録のリポジトリ。 */
    private final WorkSessionRepository sessions;

    /** 申請のリポジトリ。 */
    private final RequestRepository requests;

    /** 社員のリポジトリ。 */
    private final EmployeeRepository employees;

    /** 月次の集計。 */
    private final SummaryService summary;

    /** 日付の境界を持つ設定。 */
    private final LaborAgreementService labor;

    /** 時計。 */
    private final Clock clock;

    /** 勤務の記録の修正の履歴のリポジトリ。 */
    private final WorkSessionRevisionRepository revisions;

    /** 締めた月の変更を断る検査。 */
    private final ClosingGuard guard;

    /** 給与計算のリポジトリ（給与を確定した月の再開を断る。下書きは再開で破棄する）。 */
    private final PayrollRunRepository payrollRuns;

    /** 給与の計算に使う日数を数える。 */
    private final ClosingDayCounter dayCounter;

    /**
     * サービスを作る。
     *
     * @param closings  締めのリポジトリ
     * @param totals    確定値のリポジトリ
     * @param sessions  勤務の記録のリポジトリ
     * @param requests  申請のリポジトリ
     * @param employees 社員のリポジトリ
     * @param summary   月次の集計
     * @param labor     36協定・日付の境界の設定
     * @param clock     時計
     * @param revisions 勤務の記録の修正の履歴のリポジトリ
     * @param guard     締めた月の変更を断る検査
     * @param payrollRuns 給与計算のリポジトリ
     * @param dayCounter 給与の計算に使う日数を数えるもの
     */
    public MonthClosingService(MonthClosingRepository closings, MonthClosingTotalsRepository totals,
                               WorkSessionRepository sessions, RequestRepository requests,
                               EmployeeRepository employees, SummaryService summary, LaborAgreementService labor,
                               Clock clock, WorkSessionRevisionRepository revisions, ClosingGuard guard,
                               PayrollRunRepository payrollRuns, ClosingDayCounter dayCounter) {
        this.closings = closings;
        this.totals = totals;
        this.sessions = sessions;
        this.requests = requests;
        this.employees = employees;
        this.summary = summary;
        this.labor = labor;
        this.clock = clock;
        this.revisions = revisions;
        this.guard = guard;
        this.payrollRuns = payrollRuns;
        this.dayCounter = dayCounter;
    }

    /**
     * 月を締める前の確認（終わっているか、退勤していない記録、申請中の申請、前の月、警告）を返す。
     *
     * @param month 月
     * @return 確認の内容
     */
    @Transactional(readOnly = true)
    public ClosePreview preview(YearMonth month) {
        return preview(month, summary.forClosing(month));
    }

    /**
     * 集計を計算済みの月の、締める前の確認を返す。
     *
     * @param month     月
     * @param summaries 月の集計（{@link SummaryService#forClosing}）
     * @return 確認の内容
     */
    private ClosePreview preview(YearMonth month, List<EmployeeSummary> summaries) {
        Instant start = startOf(month);
        Instant end = startOf(month.plusMonths(1));
        boolean ended = !clock.instant().isBefore(end);
        long open = sessions.countOpenBefore(end);
        int unapproved = 0;
        int unbacked = 0;
        for (EmployeeSummary s : summaries) {
            unapproved += s.totals().unapprovedDays();
            unbacked += s.unbackedRequests();
        }
        long pending = requests.countPendingInMonth(month.atDay(1), month.atEndOfMonth(), start, end);
        return new ClosePreview(month, ended, open, pending, unapproved, unbacked,
                unclosedPrevious(month, start));
    }

    /**
     * 前の月に記録があるのに締められていないとき、その月を返す（週40時間は月をまたいで数えるため、前の月から順に締める）。
     *
     * @param month 月
     * @param start 月の始まりの時刻
     * @return 前の月（問題がなければ null）
     */
    private YearMonth unclosedPrevious(YearMonth month, Instant start) {
        YearMonth previous = month.minusMonths(1);
        if (closings.findByMonthAndReopenedAtIsNull(previous.atDay(1)).isPresent()) {
            return null;
        }
        return sessions.findEmployeeIdsWithSessions(startOf(previous), start).isEmpty() ? null : previous;
    }

    /**
     * 月を締める。その月の社員ごとの集計を、確定値として保存する。
     *
     * @param month            締める月
     * @param actorNo          締める管理者の社員番号
     * @param note             メモ（なくてもよい）
     * @param warningsAccepted 警告（申請が足りない日、打刻の裏づけがない申請）を確認したか
     * @return 締めの主キー
     * @throws BusinessRuleException 月が終わっていないとき、退勤していない記録・申請中の申請があるとき、
     *                               前の月が締まっていないとき、すでに締めてあるとき、警告を確認していないとき
     */
    public Long close(YearMonth month, String actorNo, String note, boolean warningsAccepted) {
        if (month == null) {
            throw new BusinessRuleException("月を指定してください。");
        }
        String text = optional(note, "メモ");
        Employee actor = employees.findByEmployeeNo(actorNo)
                .orElseThrow(() -> new NotFoundException("社員が見つかりません"));
        // 打刻・申請の変更（共有ロック）が終わるのを待ち、以後の変更を、締めの確定まで止める
        closings.lockExclusive();
        if (closings.findByMonthAndReopenedAtIsNull(month.atDay(1)).isPresent()) {
            throw new BusinessRuleException(label(month) + "は、すでに締めてあります。");
        }
        List<EmployeeSummary> summaries = summary.forClosing(month);
        ClosePreview p = preview(month, summaries);
        if (!p.ended()) {
            throw new BusinessRuleException(label(month) + "は、まだ終わっていないため締められません。");
        }
        if (p.unclosedPrevious() != null) {
            throw new BusinessRuleException("前の月（" + label(p.unclosedPrevious())
                    + "）が締められていません。前の月から順に締めてください。");
        }
        if (p.openSessions() > 0) {
            throw new BusinessRuleException("退勤していない記録が" + p.openSessions()
                    + "件あるため締められません。画面の一覧から、退勤の時刻を入れて終わらせてください。");
        }
        if (p.pendingRequests() > 0) {
            throw new BusinessRuleException("申請中の申請が" + p.pendingRequests()
                    + "件あるため締められません。承認・差戻し・取下げで片づけてから締めてください。");
        }
        if (p.hasWarnings() && !warningsAccepted) {
            List<String> items = new java.util.ArrayList<>();
            if (p.unapprovedDays() > 0) {
                items.add("申請が足りない日が合計" + p.unapprovedDays() + "日");
            }
            if (p.unbackedRequests() > 0) {
                items.add("打刻の裏づけがない申請が" + p.unbackedRequests() + "件");
            }
            throw new BusinessRuleException(String.join("、", items)
                    + "あります。確認したうえで、チェックを付けて締めてください。");
        }
        MonthClosing closing = closings.saveAndFlush(new MonthClosing(month, clock.instant(), actor, text));
        Map<Long, ClosingDayCounter.Counts> counts = dayCounter.count(month,
                employees.findAllById(summaries.stream().map(EmployeeSummary::employeeId).toList()));
        for (EmployeeSummary s : summaries) {
            MonthClosingTotals row = new MonthClosingTotals(closing.getId(), s);
            row.recordDays(counts.get(s.employeeId()));
            totals.save(row);
        }
        totals.flush();
        return closing.getId();
    }

    /**
     * 月を締める前に、退勤していない記録を一覧にする（管理者が退勤を入れて終わらせる）。
     *
     * @param month 月
     * @return 記録（出勤の古い順）
     */
    @Transactional(readOnly = true)
    public List<OpenSessionView> openSessions(YearMonth month) {
        return sessions.findOpenBefore(startOf(month.plusMonths(1))).stream()
                .map(s -> new OpenSessionView(s.getId(), s.getEmployee().getEmployeeNo(), s.getEmployee().getName(),
                        s.getEmployee().isActive(), s.getClockIn()))
                .toList();
    }

    /**
     * 退勤していない記録に、管理者が退勤の時刻を入れて終わらせる（退職した社員など、本人が退勤できないとき）。
     * 直す前の値と理由は、修正の履歴に残す。締めた月の記録は直せない。
     *
     * @param sessionId 記録の主キー
     * @param clockOut  退勤の時刻
     * @param reason    理由（必須）
     * @param actorNo   直す管理者の社員番号
     * @throws BusinessRuleException 勤務中の記録でないとき、時刻が規則に反するとき、時間帯が重なるとき、締めた月のとき
     */
    public void endOpenSession(Long sessionId, Instant clockOut, String reason, String actorNo) {
        String text = optional(reason, "理由");
        if (text == null) {
            throw new BusinessRuleException("理由を入力してください。");
        }
        if (clockOut == null) {
            throw new BusinessRuleException("退勤の日時を入力してください。");
        }
        Employee actor = employees.findByEmployeeNo(actorNo)
                .orElseThrow(() -> new NotFoundException("社員が見つかりません"));
        WorkSession session = sessions.findByIdForUpdate(sessionId)
                .orElseThrow(() -> new NotFoundException("記録が見つかりません"));
        if (session.getClockOut() != null) {
            throw new BusinessRuleException("この記録は、すでに退勤しています。");
        }
        Instant in = session.getClockIn();
        if (!clockOut.isAfter(in)) {
            throw new BusinessRuleException("退勤は、出勤より後の時刻にしてください。");
        }
        if (clockOut.isAfter(clock.instant())) {
            throw new BusinessRuleException("未来の日時は入れられません。");
        }
        if (java.time.Duration.between(in, clockOut).compareTo(java.time.Duration.ofHours(RequestService.MAX_SESSION_HOURS)) > 0) {
            throw new BusinessRuleException("1回の勤務は" + RequestService.MAX_SESSION_HOURS + "時間以内にしてください。");
        }
        guard.requireOpenAt(in, clockOut);
        session.clockOut(clockOut);
        try {
            sessions.flush();
        } catch (DataIntegrityViolationException e) {
            if (DbConstraints.violated(e, DbConstraints.SESSION_OVERLAP)) {
                throw new BusinessRuleException("他の勤務の記録と時間が重なっています。");
            }
            throw e;
        }
        revisions.save(WorkSessionRevision.byAdmin(session.getId(), actor.getId(), text, in, null, in, clockOut,
                clock.instant()));
    }

    /**
     * 締めを再開する（履歴は残す）。
     *
     * @param closingId 再開する締めの主キー
     * @param version   画面を開いたときの版
     * @param reason    理由（必須）
     * @param actorNo   再開する管理者の社員番号
     * @throws BusinessRuleException 理由がないとき、他の人が先に更新したとき、すでに再開されているとき
     */
    public void reopen(Long closingId, long version, String reason, String actorNo) {
        String text = optional(reason, "理由");
        if (text == null) {
            throw new BusinessRuleException("再開の理由を入力してください。");
        }
        Employee actor = employees.findByEmployeeNo(actorNo)
                .orElseThrow(() -> new NotFoundException("社員が見つかりません"));
        closings.lockExclusive();
        MonthClosing closing = closings.findById(closingId)
                .orElseThrow(() -> new NotFoundException("締めが見つかりません"));
        if (closing.getVersion() != version) {
            throw new BusinessRuleException("他の人が先に更新しました。開き直してからやり直してください。");
        }
        if (!closing.isActive()) {
            throw new BusinessRuleException("この締めは、すでに再開されています。");
        }
        // 週40時間・36協定は前の月に続くので、後の月が締まっている間は、前の月を直せないようにする
        closings.findFirstByMonthGreaterThanAndReopenedAtIsNullOrderByMonthAsc(closing.getMonth().atDay(1))
                .ifPresent(later -> {
                    throw new BusinessRuleException("後の月（" + label(later.getMonth())
                            + "）が締まっているため再開できません。新しい月から順に再開してください。");
                });
        // 給与を確定した月は再開できない（確定した給与が、締めた時点の確定値とずれないように）。下書きの計算は破棄する
        if (payrollRuns.existsByClosingIdAndStatus(closingId, PayrollStatus.CONFIRMED)) {
            throw new BusinessRuleException("給与を確定した月は、再開できません。");
        }
        closing.reopen(actor, text, clock.instant());
        // 下書きの計算を消す（問い合わせの前に、再開の更新が DB に出る）
        payrollRuns.discardDraft(closingId);
        closings.flush();
    }

    /**
     * 月のいまの締めを返す。
     *
     * @param month 月
     * @return いま有効な締め（締めていなければ空）
     */
    @Transactional(readOnly = true)
    public Optional<MonthClosing> activeClosing(YearMonth month) {
        return closings.findByMonthAndReopenedAtIsNull(month.atDay(1));
    }

    /**
     * 締めの履歴を、新しい順に返す。
     *
     * @return 締めの一覧
     */
    @Transactional(readOnly = true)
    public List<MonthClosing> history() {
        return closings.findTop100ByOrderByClosedAtDesc();
    }

    /**
     * 締めの確定値を、社員番号の順に返す。
     *
     * @param closingId 締めの主キー
     * @return 確定値
     */
    @Transactional(readOnly = true)
    public List<MonthClosingTotals> totalsOf(Long closingId) {
        return totals.findByClosingIdOrderByEmployeeNo(closingId);
    }

    /**
     * 月が締められているかを返す（画面の表示用。変更の検査は {@link ClosingGuard}）。
     *
     * @param month 月
     * @return 締めてあれば true
     */
    @Transactional(readOnly = true)
    public boolean isClosed(YearMonth month) {
        return closings.findByMonthAndReopenedAtIsNull(month.atDay(1)).isPresent();
    }

    /**
     * 月の始まりの時刻（その月の1日の、日付の境界）を返す。
     *
     * @param month 月
     * @return 時刻
     */
    private Instant startOf(YearMonth month) {
        LocalTime boundary = labor.current().getDayBoundary();
        ZoneId zone = clock.getZone();
        return month.atDay(1).atTime(boundary).atZone(zone).toInstant();
    }

    /**
     * 「2026年11月」の形の月の表記を返す。
     *
     * @param month 月
     * @return 表記
     */
    private static String label(YearMonth month) {
        return month.getYear() + "年" + month.getMonthValue() + "月";
    }

    /**
     * 任意の文章を整える（空は null、長さの上限を検査）。
     *
     * @param text  入力
     * @param label 項目名
     * @return 整えた文章（なければ null）
     */
    private static String optional(String text, String label) {
        if (text == null || text.isBlank()) {
            return null;
        }
        String t = text.replace("\r\n", "\n").strip();
        if (t.chars().anyMatch(ch -> Character.isISOControl(ch) && ch != '\n' && ch != '\t')) {
            throw new BusinessRuleException("使えない文字が含まれています。");
        }
        if (t.length() > MAX_TEXT_LENGTH) {
            throw new BusinessRuleException(label + "は" + MAX_TEXT_LENGTH + "文字以内で入力してください。");
        }
        return t;
    }
}
