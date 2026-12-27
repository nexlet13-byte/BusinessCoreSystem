package jp.businesscore.attendance.closing;

import java.time.Clock;
import java.time.Instant;
import java.time.LocalTime;
import java.time.YearMonth;
import java.time.ZoneId;
import java.util.List;
import java.util.Optional;
import jp.businesscore.attendance.common.BusinessRuleException;
import jp.businesscore.attendance.common.NotFoundException;
import jp.businesscore.attendance.employee.Employee;
import jp.businesscore.attendance.employee.EmployeeRepository;
import jp.businesscore.attendance.labor.LaborAgreementService;
import jp.businesscore.attendance.punch.WorkSessionRepository;
import jp.businesscore.attendance.request.RequestRepository;
import jp.businesscore.attendance.summary.EmployeeSummary;
import jp.businesscore.attendance.summary.SummaryService;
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
     */
    public MonthClosingService(MonthClosingRepository closings, MonthClosingTotalsRepository totals,
                               WorkSessionRepository sessions, RequestRepository requests,
                               EmployeeRepository employees, SummaryService summary, LaborAgreementService labor,
                               Clock clock) {
        this.closings = closings;
        this.totals = totals;
        this.sessions = sessions;
        this.requests = requests;
        this.employees = employees;
        this.summary = summary;
        this.labor = labor;
        this.clock = clock;
    }

    /**
     * 月を締める前の確認（終わっているか、退勤していない記録、警告）を返す。
     *
     * @param month 月
     * @return 確認の内容
     */
    @Transactional(readOnly = true)
    public ClosePreview preview(YearMonth month) {
        Instant start = startOf(month);
        Instant end = startOf(month.plusMonths(1));
        boolean ended = !clock.instant().isBefore(end);
        long open = sessions.countOpenBefore(end);
        int unapproved = 0;
        for (EmployeeSummary s : summary.forClosing(month)) {
            unapproved += s.totals().unapprovedDays();
        }
        long pending = requests.countPendingInMonth(month.atDay(1), month.atEndOfMonth(), start, end);
        return new ClosePreview(month, ended, open, unapproved, pending);
    }

    /**
     * 月を締める。その月の社員ごとの集計を、確定値として保存する。
     *
     * @param month            締める月
     * @param actorNo          締める管理者の社員番号
     * @param note             メモ（なくてもよい）
     * @param warningsAccepted 警告（申請が足りない日・申請中の申請）を確認したか
     * @return 締めの主キー
     * @throws BusinessRuleException 月が終わっていないとき、退勤していない記録があるとき、すでに締めてあるとき、
     *                               警告を確認していないとき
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
        ClosePreview p = preview(month);
        if (!p.ended()) {
            throw new BusinessRuleException(label(month) + "は、まだ終わっていないため締められません。");
        }
        if (p.openSessions() > 0) {
            throw new BusinessRuleException("退勤していない記録が" + p.openSessions()
                    + "件あるため締められません。退勤の打刻か、打刻の修正で、記録を終わらせてください。");
        }
        if (p.hasWarnings() && !warningsAccepted) {
            throw new BusinessRuleException("申請が足りない日（" + p.unapprovedDays() + "日）か、申請中の申請（"
                    + p.pendingRequests() + "件）があります。確認したうえで、チェックを付けて締めてください。");
        }
        MonthClosing closing = closings.saveAndFlush(new MonthClosing(month, clock.instant(), actor, text));
        for (EmployeeSummary s : summary.forClosing(month)) {
            totals.save(new MonthClosingTotals(closing.getId(), s));
        }
        totals.flush();
        return closing.getId();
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
        closing.reopen(actor, text, clock.instant());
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
        String t = text.strip();
        if (t.length() > MAX_TEXT_LENGTH) {
            throw new BusinessRuleException(label + "は" + MAX_TEXT_LENGTH + "文字以内で入力してください。");
        }
        return t;
    }
}
