package jp.businesscore.attendance.request;

import java.time.Clock;
import java.time.Instant;
import java.time.LocalDate;
import java.time.LocalDateTime;
import java.time.temporal.ChronoUnit;
import java.time.format.DateTimeFormatter;
import java.time.Duration;
import java.util.ArrayList;
import java.util.HashMap;
import java.util.List;
import java.util.Map;
import java.util.Set;
import java.util.stream.Collectors;
import jp.businesscore.attendance.closing.ClosingGuard;
import jp.businesscore.attendance.common.BusinessRuleException;
import jp.businesscore.attendance.common.DbConstraints;
import jp.businesscore.attendance.common.NotFoundException;
import jp.businesscore.attendance.employee.Employee;
import jp.businesscore.attendance.employee.EmployeeRepository;
import jp.businesscore.attendance.employee.Role;
import jp.businesscore.attendance.punch.WorkSession;
import jp.businesscore.attendance.punch.WorkSessionRepository;
import jp.businesscore.attendance.punch.WorkSessionRevision;
import jp.businesscore.attendance.punch.WorkSessionRevisionRepository;
import jp.businesscore.attendance.summary.Interval;
import jp.businesscore.attendance.summary.PunchCoverage;
import org.springframework.dao.CannotAcquireLockException;
import org.springframework.dao.DataIntegrityViolationException;
import org.springframework.stereotype.Service;
import org.springframework.transaction.annotation.Transactional;

/**
 * 申請（打刻の修正、休暇、時間外・休日労働と、それぞれの取消）の提出・承認・差戻し・取下げと、一覧・詳細の参照。
 *
 * <p>申請は、承認ルート（{@link RouteProvider}）の段を1つずつ承認されて確定する。確定したとき、
 * 勤務の記録を直し、直す前の値を履歴に残す。承認者の判定は {@link ApproverResolver}。
 * 失敗したときは例外で全体を巻き戻すので、「途中まで承認された」状態は残らない。
 */
@Service
@Transactional
public class RequestService {

    /** 理由・コメントの最大の長さ。 */
    public static final int MAX_TEXT_LENGTH = 200;

    /** 日時の表示の書式。 */
    private static final DateTimeFormatter DATE_TIME = DateTimeFormatter.ofPattern("yyyy-MM-dd HH:mm");

    /** 1組の勤務の長さの上限（時間）。年・日付の打ち間違いを、承認者の目視だけに頼らず止める。 */
    public static final int MAX_SESSION_HOURS = 24;

    /** 何日前まで申請できるか（日数）。 */
    public static final int MAX_PAST_DAYS = 366;

    /** 主キーを指定しない（除外なし）ことを表す値。 */
    private static final long NO_EXCLUDE = -1L;

    /** 申請のリポジトリ。 */
    private final RequestRepository requests;

    /** 履歴のリポジトリ。 */
    private final RequestEventRepository events;

    /** 社員のリポジトリ。 */
    private final EmployeeRepository employees;

    /** 勤務の記録のリポジトリ。 */
    private final WorkSessionRepository sessions;

    /** 勤務の記録の修正の履歴のリポジトリ。 */
    private final WorkSessionRevisionRepository revisions;

    /** 承認ルートを返すもの。 */
    private final RouteProvider routes;

    /** 承認者の判定。 */
    private final ApproverResolver approvers;

    /** 時計。 */
    private final Clock clock;

    /** 締めた月の変更を断る検査。 */
    private final ClosingGuard closingGuard;

    /** 代休と休日労働のひもづけの説明。 */
    private final CompensatoryNotes compensatoryNotes;

    /**
     * サービスを作る。
     *
     * @param requests  申請のリポジトリ
     * @param events    履歴のリポジトリ
     * @param employees 社員のリポジトリ
     * @param sessions  勤務の記録のリポジトリ
     * @param revisions 修正の履歴のリポジトリ
     * @param routes    承認ルートを返すもの
     * @param approvers 承認者の判定
     * @param clock     時計
     * @param closingGuard 締めた月の変更を断る検査
     * @param compensatoryNotes 代休と休日労働のひもづけの説明
     */
    public RequestService(RequestRepository requests, RequestEventRepository events, EmployeeRepository employees,
                          WorkSessionRepository sessions, WorkSessionRevisionRepository revisions,
                          RouteProvider routes, ApproverResolver approvers, Clock clock,
                          ClosingGuard closingGuard, CompensatoryNotes compensatoryNotes) {
        this.requests = requests;
        this.events = events;
        this.employees = employees;
        this.sessions = sessions;
        this.revisions = revisions;
        this.routes = routes;
        this.approvers = approvers;
        this.clock = clock;
        this.closingGuard = closingGuard;
        this.compensatoryNotes = compensatoryNotes;
    }

    /**
     * 打刻の修正を申請する。
     *
     * @param employeeNo      申請者の社員番号（ログイン中の本人）
     * @param targetSessionId 修正する記録の主キー（打刻漏れの追加なら null）
     * @param clockIn         希望の出勤
     * @param clockOut        希望の退勤
     * @param reason          理由
     * @return 申請の主キー
     * @throws BusinessRuleException 入力が規則に反するとき、承認者がいないとき
     */
    public Long submitCorrection(String employeeNo, Long targetSessionId, Instant clockIn, Instant clockOut,
                                 String reason) {
        Employee applicant = employees.findByEmployeeNo(employeeNo)
                .orElseThrow(() -> new NotFoundException("社員が見つかりません: " + employeeNo));
        String text = requireText(reason, "理由");
        Instant in = clockIn;
        Instant out = clockOut;
        if (targetSessionId != null) {
            WorkSession target = sessions.findByIdAndEmployee_EmployeeNo(targetSessionId, employeeNo)
                    .orElseThrow(() -> new BusinessRuleException("修正する打刻が見つかりません。"));
            if (target.getClockOut() == null) {
                throw new BusinessRuleException("勤務中の記録は、先に退勤してから修正を申請してください。");
            }
            // 直す前の記録が、締めた月にあるものは直せない
            closingGuard.requireOpenAt(target.getClockIn(), target.getClockOut());
            // 入力欄は分までなので、分が元の記録と同じ側は、秒を含む元の時刻のままにする（触っていない時刻を変えない）
            in = keepIfSameMinute(in, target.getClockIn());
            out = keepIfSameMinute(out, target.getClockOut());
            if (in != null && out != null && in.equals(target.getClockIn()) && out.equals(target.getClockOut())) {
                throw new BusinessRuleException("いまの記録と同じ内容です。修正する日時を変えてください。");
            }
            if (requests.existsByTargetSessionIdAndStatus(targetSessionId, RequestStatus.PENDING)) {
                throw new BusinessRuleException("この記録には、申請中の修正があります。");
            }
        }
        validateTimes(in, out);
        requireNoOverlap(employeeNo, targetSessionId, in, out);
        if (requests.existsPendingOverlapping(employeeNo, in, out)) {
            throw new BusinessRuleException("申請中の別の修正と、時間が重なっています。");
        }

        return submitNew(AttendanceRequest.correction(applicant, targetSessionId, in, out, text, clock.instant()),
                applicant);
    }

    /**
     * 作った申請を提出する（種類によらない後半。承認ルートの写し、保存、履歴、最初の段を承認待ちにする）。
     * 同時の操作で DB の制約が拒否したときは、利用者向けのメッセージに直す。
     *
     * @param request   段をまだ持たない、申請中の申請
     * @param applicant 申請者
     * @return 申請の主キー
     * @throws BusinessRuleException 同時の申請と重なったとき、承認者がいないとき
     */
    Long submitNew(AttendanceRequest request, Employee applicant) {
        requireNotClosed(request);
        List<RouteStep> route = routes.route(applicant, request.getType().routeType());
        if (route.isEmpty()) {
            throw new IllegalStateException("承認ルートに段がありません");
        }
        route.forEach(s -> request.addStep(s.resolver(), s.employeeId()));
        try {
            requests.saveAndFlush(request);
        } catch (DataIntegrityViolationException e) {
            // 確認のあとに、同じ申請が同時に入った（DB の制約が2つ目を拒否した）
            throw conflictOrSame(e);
        } catch (CannotAcquireLockException e) {
            // 排他制約の待ち合わせでデッドロックになった（片方が選ばれて失敗する）
            throw new BusinessRuleException("同じ内容の申請が同時に行われました。画面を開き直してください。");
        }
        record(request, null, EventAction.SUBMITTED, applicant, null);
        if (!activateNext(request, 0, null)) {
            throw new BusinessRuleException("承認者がいません。管理者に連絡してください。");
        }
        return request.getId();
    }

    /**
     * DB の制約違反が、申請どうしの競合（同時の操作）によるものなら、利用者向けの例外にして返す。
     *
     * @param e 制約違反
     * @return 投げる例外（知っている制約でなければ、そのまま）
     */
    private static RuntimeException conflictOrSame(DataIntegrityViolationException e) {
        if (DbConstraints.violated(e, DbConstraints.ONE_PENDING_PER_TARGET)) {
            return new BusinessRuleException("この記録には、申請中の修正があります。");
        }
        if (DbConstraints.violated(e, DbConstraints.LEAVE_OVERLAP)) {
            return new BusinessRuleException("申請中か承認済みの休暇と、期間が重なっています。");
        }
        if (DbConstraints.violated(e, DbConstraints.OVERTIME_OVERLAP)) {
            return new BusinessRuleException("申請中か承認済みの時間外・休日労働と、時間が重なっています。");
        }
        if (DbConstraints.violated(e, DbConstraints.ONE_PENDING_CANCEL)
                || DbConstraints.violated(e, DbConstraints.ONE_APPROVED_CANCEL)
                || DbConstraints.violated(e, DbConstraints.ONE_CANCELLED_BY)) {
            return new BusinessRuleException("この申請には、すでに取消の申請があります。");
        }
        return e;
    }

    /**
     * 入力の時刻が、元の時刻と「分」まで同じなら、元の時刻（秒を含む）を返す。
     *
     * @param input    入力の時刻（null 可）
     * @param original 元の時刻
     * @return 同じ分なら元の時刻、そうでなければ入力のまま
     */
    private static Instant keepIfSameMinute(Instant input, Instant original) {
        if (input != null && input.truncatedTo(ChronoUnit.MINUTES).equals(original.truncatedTo(ChronoUnit.MINUTES))) {
            return original;
        }
        return input;
    }

    /**
     * 修正の申請の入力欄に、最初から入れておく値（対象の記録の、いまの出勤・退勤）。
     *
     * @param clockIn  出勤（{@code yyyy-MM-dd'T'HH:mm}）
     * @param clockOut 退勤（{@code yyyy-MM-dd'T'HH:mm}）
     */
    public record Draft(String clockIn, String clockOut) {
    }

    /**
     * 修正の対象の記録から、入力欄の初期値を作る。
     *
     * @param employeeNo 社員番号（ログイン中の本人）
     * @param sessionId  修正する記録の主キー
     * @return 初期値
     * @throws BusinessRuleException 本人の退勤済みの記録でないとき
     */
    @Transactional(readOnly = true)
    public Draft draft(String employeeNo, Long sessionId) {
        WorkSession s = sessions.findByIdAndEmployee_EmployeeNo(sessionId, employeeNo)
                .orElseThrow(() -> new BusinessRuleException("修正する打刻が見つかりません。"));
        if (s.getClockOut() == null) {
            throw new BusinessRuleException("勤務中の記録は、先に退勤してから修正を申請してください。");
        }
        DateTimeFormatter input = DateTimeFormatter.ofPattern("yyyy-MM-dd'T'HH:mm");
        return new Draft(LocalDateTime.ofInstant(s.getClockIn(), clock.getZone()).format(input),
                LocalDateTime.ofInstant(s.getClockOut(), clock.getZone()).format(input));
    }

    /**
     * 現在の段を承認する。最後の段なら、申請が確定して記録が直る。
     *
     * @param id              申請の主キー
     * @param expectedVersion 画面を開いたときの版（違えば、他の人が先に更新している）
     * @param actorNo         操作する社員の社員番号
     * @param comment         コメント（なくてもよい。管理者の代行のときは必須）
     * @throws BusinessRuleException 承認できないとき（申請中でない、版が違う、権限がない、確定時の検査に反する、
     *                               管理者の代行でコメントがない）
     */
    public void approve(Long id, long expectedVersion, String actorNo, String comment) {
        Employee actor = actor(actorNo);
        AttendanceRequest request = loadVisible(id, actor);
        Acting acting = currentStepFor(request, expectedVersion, actor);
        // 途中の段でも、締めた月に触れる申請は承認できない（最後の段の確定時にも、もう一度検査する）
        requireNotClosed(request);
        RequestStep step = acting.step();
        String text = acting.who().mode() == ApprovalMode.PROXY ? requireText(comment, "代行の理由のコメント")
                : optionalText(comment);
        step.approve(actor, clock.instant(), text, acting.who().mode(), acting.who().actingFor());
        record(request, step.getStepNo(), EventAction.APPROVED, actor, text, acting.who());
        if (!activateNext(request, step.getStepNo(), null)) {
            // 先に確定の状態にする（途中で DB へ書き出されても、「申請中なのに承認待ちの段がない」状態を作らない）
            request.markApproved();
            applyOnApproval(request);
        }
    }

    /**
     * 現在の段で差戻す（全体が差戻しになる）。
     *
     * @param id              申請の主キー
     * @param expectedVersion 画面を開いたときの版
     * @param actorNo         操作する社員の社員番号
     * @param comment         コメント（必須）
     * @throws BusinessRuleException 差戻せないとき、コメントがないとき
     */
    public void reject(Long id, long expectedVersion, String actorNo, String comment) {
        Employee actor = actor(actorNo);
        AttendanceRequest request = loadVisible(id, actor);
        Acting acting = currentStepFor(request, expectedVersion, actor);
        RequestStep step = acting.step();
        String text = requireText(comment, "差戻しのコメント");
        step.reject(actor, clock.instant(), text, acting.who().mode(), acting.who().actingFor());
        request.markRejected();
        record(request, step.getStepNo(), EventAction.REJECTED, actor, text, acting.who());
    }

    /**
     * 申請を取り下げる（申請者本人だけ、確定前だけ）。
     *
     * @param id      申請の主キー
     * @param actorNo 操作する社員の社員番号
     * @throws BusinessRuleException 本人でないとき、申請中でないとき
     */
    public void withdraw(Long id, String actorNo) {
        Employee actor = actor(actorNo);
        AttendanceRequest request = loadVisible(id, actor);
        if (!request.getEmployee().getId().equals(actor.getId())) {
            throw new BusinessRuleException("取り下げられるのは、申請した本人だけです。");
        }
        requirePending(request);
        request.markWithdrawn();
        record(request, null, EventAction.WITHDRAWN, actor, null);
    }

    /**
     * 社員が、申請を見られるかを返す（操作に失敗したあとの、戻り先の決定に使う）。
     *
     * @param id      申請の主キー
     * @param actorNo 社員番号
     * @return 見られれば true
     */
    @Transactional(readOnly = true)
    public boolean canView(Long id, String actorNo) {
        Employee actor = actor(actorNo);
        return requests.findWithStepsById(id).map(r -> mayView(r, actor)).orElse(false);
    }

    /**
     * 自分の申請を、新しい順に返す。
     *
     * @param employeeNo 社員番号
     * @return 申請の一覧（履歴は空）
     */
    @Transactional(readOnly = true)
    public List<RequestView> findMine(String employeeNo) {
        Employee actor = actor(employeeNo);
        return toViews(requests.findTop100ByEmployee_EmployeeNoOrderByCreatedAtDescIdDesc(employeeNo), actor, null,
                false, false);
    }

    /**
     * 自分が、いま承認できる申請を、古い順に返す。
     *
     * @param actorNo 社員番号
     * @return 申請の一覧（履歴は空）
     */
    @Transactional(readOnly = true)
    public List<RequestView> findAwaitingFor(String actorNo) {
        Employee actor = actor(actorNo);
        if (!ApproverResolver.isApprover(actor)) {
            return List.of();
        }
        ApproverResolver.Context ctx = approvers.context();
        List<AttendanceRequest> mine = requests.findByStatusOrderByCreatedAtAscIdAsc(RequestStatus.PENDING).stream()
                .filter(r -> approvers.canApprove(actor, r, r.currentStepEntity(), ctx)).toList();
        return toViews(mine, actor, ctx, false, true);
    }

    /**
     * 申請の詳細を返す。見てよいのは、申請者、いま承認できる人、すでに承認・差戻しした人、管理者だけ。
     *
     * @param id      申請の主キー
     * @param actorNo 見る社員の社員番号
     * @return 申請（履歴つき）
     * @throws NotFoundException 見つからない、または見てはいけないとき（存在を知らせない）
     */
    @Transactional(readOnly = true)
    public RequestView get(Long id, String actorNo) {
        Employee actor = actor(actorNo);
        AttendanceRequest r = loadVisible(id, actor);
        return toViews(List.of(r), actor, null, true, true).get(0);
    }

    /**
     * 申請を、各段と一緒に読む。見てはいけない人には、存在しないのと同じ応答（見つからない）にする。
     *
     * @param id    主キー
     * @param actor 操作・閲覧する社員
     * @return 申請
     * @throws NotFoundException 見つからない、または見てはいけないとき
     */
    private AttendanceRequest loadVisible(Long id, Employee actor) {
        AttendanceRequest r = requests.findWithStepsById(id)
                .orElseThrow(() -> new NotFoundException("申請が見つかりません: " + id));
        if (!mayView(r, actor)) {
            throw new NotFoundException("申請が見つかりません: " + id);
        }
        return r;
    }

    /**
     * 操作する社員を読む。
     *
     * @param employeeNo 社員番号
     * @return 社員
     */
    private Employee actor(String employeeNo) {
        return employees.findByEmployeeNo(employeeNo)
                .orElseThrow(() -> new NotFoundException("社員が見つかりません: " + employeeNo));
    }

    /**
     * 承認・差戻しの前の検査をして、現在の段を返す。
     *
     * @param request         申請
     * @param expectedVersion 画面の版
     * @param actor           操作する社員
     * @return 現在の段と、操作する人の資格
     */
    private Acting currentStepFor(AttendanceRequest request, long expectedVersion, Employee actor) {
        requirePending(request);
        RequestStep step = request.currentStepEntity();
        ApproverResolver.Candidate who = approvers.qualificationOf(actor, request, step, null)
                .orElseThrow(() -> new BusinessRuleException("この申請を承認・差戻しする権限がありません。"));
        if (request.getVersion() != expectedVersion) {
            throw new BusinessRuleException("他の人が先に更新しました。開き直してから、やり直してください。");
        }
        return new Acting(step, who);
    }

    /**
     * 操作の対象の段と、操作する人の資格。
     *
     * @param step 現在の段
     * @param who  操作する人と資格
     */
    private record Acting(RequestStep step, ApproverResolver.Candidate who) {
    }

    /**
     * 申請中であることを確かめる。
     *
     * @param request 申請
     */
    private static void requirePending(AttendanceRequest request) {
        if (request.getStatus() != RequestStatus.PENDING) {
            throw new BusinessRuleException("この申請は、すでに処理されています（" + request.getStatus().getLabel() + "）。");
        }
    }

    /**
     * 次の段を、承認待ちにする。承認できる人がいない段は飛ばす（履歴に残す）。
     *
     * @param request  申請
     * @param fromStep この番号より後の段から探す
     * @param context  先に読んだ判定の情報（なければ null）
     * @return 承認待ちになった段があれば true。最後まで飛ばした（残りの段がない）なら false
     */
    private boolean activateNext(AttendanceRequest request, int fromStep, ApproverResolver.Context context) {
        ApproverResolver.Context ctx = context;
        for (RequestStep s : request.getSteps()) {
            if (s.getStepNo() <= fromStep || s.getStatus() != StepStatus.WAITING) {
                continue;
            }
            if (ctx == null) {
                ctx = approvers.context();
            }
            if (approvers.candidates(request, s, ctx).isEmpty()) {
                s.skip();
                record(request, s.getStepNo(), EventAction.SKIPPED, null, "承認できる人がいないため省略");
                continue;
            }
            s.activate();
            request.setCurrentStep(s.getStepNo());
            return true;
        }
        return false;
    }

    /**
     * 確定した申請を、種類に応じて反映する（打刻の修正は記録を直す。休暇・時間外・休日労働は確定した申請そのものが
     * 記録なので、何もしない。取消は、元の申請を取り消す）。
     *
     * @param request 確定した申請
     * @throws BusinessRuleException 提出のあとに状況が変わり、反映できないとき
     */
    private void applyOnApproval(AttendanceRequest request) {
        // 提出のあとに月が締められたときは、確定させない（差戻しはできる）
        requireNotClosed(request);
        switch (request.getType()) {
            case PUNCH_CORRECTION -> applyCorrection(request);
            case LEAVE, OVERTIME -> { }
            case LEAVE_CANCEL, OVERTIME_CANCEL -> applyCancel(request);
            default -> throw new IllegalStateException("未対応の種類: " + request.getType());
        }
    }

    /**
     * 確定した取消の申請で、元の申請（休暇・時間外・休日労働）を取り消す（元の申請に、取消の申請の主キーを入れる）。
     *
     * @param request 確定した取消の申請
     * @throws BusinessRuleException 元の申請がすでに取り消されているなど、取り消せないとき
     */
    private void applyCancel(AttendanceRequest request) {
        // 同じ申請への取消の提出と競合しないよう、元の申請の行をロックして読む
        try {
            // 読む前に、確定した取消の申請の更新が DB に出る（その制約違反もここで翻訳する）
            AttendanceRequest target = requests.findByIdForUpdate(request.getTargetRequestId())
                    .orElseThrow(() -> new IllegalStateException(
                            "取り消す申請がありません: " + request.getTargetRequestId()));
            if (target.getStatus() != RequestStatus.APPROVED || target.getCancelledById() != null) {
                throw new BusinessRuleException("取り消す申請が、すでに取り消されています。差戻ししてください。");
            }
            if (request.getType() == RequestType.OVERTIME_CANCEL
                    && requests.sumActiveCompensatoryDays(target.getId()).signum() > 0) {
                throw new BusinessRuleException("この休日労働には、有効な代休がひもづいています。差戻しして、先に代休を取り消してください。");
            }
            target.markCancelledBy(request.getId());
            requests.flush();
        } catch (DataIntegrityViolationException e) {
            throw conflictOrSame(e);
        }
    }

    /**
     * 確定した修正を、勤務の記録に反映する（直す前の値は履歴に残す）。確定の直前に、検査をもう一度行う。
     *
     * @param request 申請
     * @throws BusinessRuleException 提出のあとに状況が変わり、反映できないとき
     */
    private void applyCorrection(AttendanceRequest request) {
        Employee applicant = request.getEmployee();
        Instant in = request.getProposedClockIn();
        Instant out = request.getProposedClockOut();
        Instant now = clock.instant();
        Long targetId = request.getTargetSessionId();
        requireNoOverlap(applicant.getEmployeeNo(), targetId, in, out);
        if (targetId != null) {
            WorkSession s = sessions.findByIdAndEmployee_EmployeeNo(targetId, applicant.getEmployeeNo())
                    .orElseThrow(() -> new BusinessRuleException("修正する打刻が見つかりません。差戻ししてください。"));
            if (s.getClockOut() == null) {
                throw new BusinessRuleException("対象の記録が勤務中です。差戻ししてください。");
            }
            closingGuard.requireOpenAt(s.getClockIn(), s.getClockOut());
            Instant beforeIn = s.getClockIn();
            Instant beforeOut = s.getClockOut();
            s.correct(workDate(in), in, out);
            flushSessions();
            revisions.save(new WorkSessionRevision(s.getId(), request.getId(), beforeIn, beforeOut, in, out, now));
        } else {
            // 退勤の時刻を入れてから保存する（勤務中の行が一時的にできると、部分一意索引に当たりうる）
            WorkSession s = new WorkSession(applicant, workDate(in), in);
            s.clockOut(out);
            saveSession(s);
            revisions.save(new WorkSessionRevision(s.getId(), request.getId(), null, null, in, out, now));
        }
    }

    /**
     * 勤務の記録を DB に書き出す。同時の承認で時間帯が重なったときは、DB の排他制約が拒否するので、利用者向けの例外にする。
     *
     * @throws BusinessRuleException 他の記録と時間が重なったとき
     */
    private void flushSessions() {
        try {
            sessions.flush();
        } catch (DataIntegrityViolationException e) {
            throw overlapOrSame(e);
        }
    }

    /**
     * 新しい勤務の記録を保存して、DB に書き出す。主キーの採番で INSERT がすぐに実行されるので、重なりの拒否もここで起きる。
     *
     * @param s 新しい記録
     * @throws BusinessRuleException 他の記録と時間が重なったとき
     */
    private void saveSession(WorkSession s) {
        try {
            sessions.saveAndFlush(s);
        } catch (DataIntegrityViolationException e) {
            throw overlapOrSame(e);
        }
    }

    /**
     * 記録の重なりの制約違反なら利用者向けの例外に、それ以外ならそのまま返す。
     *
     * @param e 制約違反
     * @return 投げる例外
     */
    private static RuntimeException overlapOrSame(DataIntegrityViolationException e) {
        if (DbConstraints.violated(e, DbConstraints.SESSION_OVERLAP)) {
            return new BusinessRuleException("他の勤務の記録と時間が重なっています。差戻ししてください。");
        }
        return e;
    }

    /**
     * 申請が触れる月が、どれも締められていないことを確かめる（提出と、確定の両方で呼ぶ）。
     * 打刻の修正は希望の時刻、休暇は期間、時間外・休日労働は日付、取消は取り消す申請の日付で見る。
     *
     * @param request 申請
     * @throws BusinessRuleException 締めた月に触れるとき
     */
    private void requireNotClosed(AttendanceRequest request) {
        switch (request.getType()) {
            case PUNCH_CORRECTION -> closingGuard.requireOpenAt(request.getProposedClockIn(),
                    request.getProposedClockOut());
            case LEAVE -> closingGuard.requireOpenDates(request.getLeaveStart(), request.getLeaveEnd());
            case OVERTIME -> closingGuard.requireOpenDates(request.getOvertimeDate(), request.getOvertimeDate());
            case LEAVE_CANCEL, OVERTIME_CANCEL -> {
                // 元の申請は、取消の提出・確定と同じように、行をロックして読む（状態の検査が古い値にならないように）
                AttendanceRequest target = requests.findByIdForUpdate(request.getTargetRequestId())
                        .orElseThrow(() -> new IllegalStateException(
                                "取り消す申請がありません: " + request.getTargetRequestId()));
                if (target.getType() == RequestType.LEAVE) {
                    closingGuard.requireOpenDates(target.getLeaveStart(), target.getLeaveEnd());
                } else {
                    closingGuard.requireOpenDates(target.getOvertimeDate(), target.getOvertimeDate());
                }
            }
            default -> throw new IllegalStateException("未対応の種類: " + request.getType());
        }
    }

    /**
     * 出勤時刻の日本時間の日付を返す。
     *
     * @param in 出勤の時刻
     * @return 日付
     */
    private LocalDate workDate(Instant in) {
        return in.atZone(clock.getZone()).toLocalDate();
    }

    /**
     * 希望の時刻を検査する（両方あり、退勤が出勤より後、未来でない）。
     *
     * @param in  出勤
     * @param out 退勤
     */
    private void validateTimes(Instant in, Instant out) {
        if (in == null || out == null) {
            throw new BusinessRuleException("出勤と退勤の日時を入力してください。");
        }
        if (!out.isAfter(in)) {
            throw new BusinessRuleException("退勤は出勤より後の日時にしてください。");
        }
        Instant now = clock.instant();
        if (out.isAfter(now)) {
            throw new BusinessRuleException("未来の日時は申請できません。");
        }
        if (Duration.between(in, out).compareTo(Duration.ofHours(MAX_SESSION_HOURS)) > 0) {
            throw new BusinessRuleException("1組の勤務は" + MAX_SESSION_HOURS + "時間以内にしてください。日付を確かめてください。");
        }
        if (in.isBefore(now.minus(Duration.ofDays(MAX_PAST_DAYS)))) {
            throw new BusinessRuleException(MAX_PAST_DAYS + "日より前の分は申請できません。日付を確かめてください。");
        }
    }

    /**
     * 本人の他の記録と時間が重ならないことを確かめる。
     *
     * @param employeeNo 社員番号
     * @param excludeId  修正の対象の記録（追加なら null）
     * @param in         出勤
     * @param out        退勤
     */
    private void requireNoOverlap(String employeeNo, Long excludeId, Instant in, Instant out) {
        long exclude = excludeId == null ? NO_EXCLUDE : excludeId;
        if (sessions.existsOverlapping(employeeNo, exclude, in, out)) {
            throw new BusinessRuleException("他の勤務の記録と時間が重なっています。");
        }
    }

    /**
     * 理由・コメントを検査して、前後の空白を取り除いて返す。
     *
     * @param text  入力
     * @param label 項目名（メッセージ用）
     * @return 取り除いた文字列
     */
    static String requireText(String text, String label) {
        String t = normalize(text);
        if (t.isEmpty() || t.length() > MAX_TEXT_LENGTH) {
            throw new BusinessRuleException(label + "は1〜" + MAX_TEXT_LENGTH + "文字で入力してください。");
        }
        return t;
    }

    /**
     * 任意のコメントを検査して返す（空なら null）。
     *
     * @param text 入力
     * @return 取り除いた文字列（空なら null）
     */
    private static String optionalText(String text) {
        String t = normalize(text);
        if (t.length() > MAX_TEXT_LENGTH) {
            throw new BusinessRuleException("コメントは" + MAX_TEXT_LENGTH + "文字以内で入力してください。");
        }
        return t.isEmpty() ? null : t;
    }

    /**
     * 入力の文章を整える（前後の空白を取り、改行は1文字にそろえる）。制御文字（改行・タブ以外）は断る。
     *
     * @param text 入力（null 可）
     * @return 整えた文字列
     */
    private static String normalize(String text) {
        String t = text == null ? "" : text.replace("\r\n", "\n").strip();
        if (t.chars().anyMatch(c -> Character.isISOControl(c) && c != '\n' && c != '\t')) {
            throw new BusinessRuleException("使えない文字が含まれています。");
        }
        return t;
    }

    /**
     * 履歴を1行残す。
     *
     * @param request 申請
     * @param stepNo  段の番号（なければ null）
     * @param action  操作
     * @param actor   操作した社員（なければ null）
     * @param comment コメント
     */
    private void record(AttendanceRequest request, Integer stepNo, EventAction action, Employee actor,
                        String comment) {
        events.save(new RequestEvent(request.getId(), stepNo, action, actor, clock.instant(), comment));
    }

    /**
     * 承認・差戻しの履歴を、操作した人の資格つきで1行残す。
     *
     * @param request 申請
     * @param stepNo  段の番号
     * @param action  操作
     * @param actor   操作した社員
     * @param comment コメント
     * @param who     操作した人の資格
     */
    private void record(AttendanceRequest request, Integer stepNo, EventAction action, Employee actor,
                        String comment, ApproverResolver.Candidate who) {
        events.save(new RequestEvent(request.getId(), stepNo, action, actor, clock.instant(), comment, who.mode(),
                who.actingFor()));
    }

    /**
     * 申請を見てよいかを返す。
     *
     * @param r     申請
     * @param actor 見る社員
     * @return 見てよければ true
     */
    private boolean mayView(AttendanceRequest r, Employee actor) {
        if (r.getEmployee().getId().equals(actor.getId()) || actor.getRole() == Role.ADMIN) {
            return true;
        }
        boolean decided = r.getSteps().stream()
                .anyMatch(s -> s.getDecidedBy() != null && s.getDecidedBy().getId().equals(actor.getId()));
        boolean actedFor = r.getSteps().stream()
                .anyMatch(s -> s.getActedFor() != null && s.getActedFor().getId().equals(actor.getId()));
        return decided || actedFor || (r.getStatus() == RequestStatus.PENDING
                && approvers.canApprove(actor, r, r.currentStepEntity(), null));
    }

    /**
     * 画面用の表示に変える。対象の記録・修正の履歴は、まとめて読む（1件ずつ読まない）。
     *
     * @param rs         申請
     * @param actor      見る社員
     * @param ctx        先に読んだ判定の情報（なければ null）
     * @param withEvents 履歴も読むか
     * @param decisions  「承認・差戻しできるか」を判定するか（自分の申請の一覧では不要）
     * @return 表示
     */
    private List<RequestView> toViews(List<AttendanceRequest> rs, Employee actor, ApproverResolver.Context ctx,
                                      boolean withEvents, boolean decisions) {
        Set<Long> targetIds = rs.stream().map(AttendanceRequest::getTargetSessionId).filter(t -> t != null)
                .collect(Collectors.toSet());
        Map<Long, WorkSession> targets = new HashMap<>();
        sessions.findAllById(targetIds).forEach(t -> targets.put(t.getId(), t));
        Set<Long> approvedIds = rs.stream().filter(r -> r.getStatus() == RequestStatus.APPROVED)
                .map(AttendanceRequest::getId).collect(Collectors.toSet());
        Map<Long, WorkSessionRevision> revisionByRequest = new HashMap<>();
        if (!approvedIds.isEmpty()) {
            revisions.findByRequestIdIn(approvedIds).forEach(v -> revisionByRequest.put(v.getRequestId(), v));
        }
        // 取消の申請が指す元の申請と、取消を申請できる申請（自分の確定した休暇・時間外・休日労働で、申請中の取消がないもの）
        Set<Long> cancelTargetIds = rs.stream().map(AttendanceRequest::getTargetRequestId).filter(t -> t != null)
                .collect(Collectors.toSet());
        Map<Long, AttendanceRequest> cancelTargets = new HashMap<>();
        if (!cancelTargetIds.isEmpty()) {
            requests.findAllById(cancelTargetIds).forEach(t -> cancelTargets.put(t.getId(), t));
        }
        Set<Long> cancellableIds = rs.stream().filter(r -> isCancellable(r, actor)).map(AttendanceRequest::getId)
                .collect(Collectors.toSet());
        Set<Long> pendingCancel = cancellableIds.isEmpty() ? Set.of()
                : requests.findPendingCancelTargetIds(cancellableIds);
        // ひもづけの説明は詳細の画面だけに出す（一覧では読まない）
        Map<Long, String> notes = withEvents ? compensatoryNotes.notesFor(rs, actor) : Map.of();
        List<RequestView> result = new ArrayList<>();
        for (AttendanceRequest r : rs) {
            boolean canCancel = cancellableIds.contains(r.getId()) && !pendingCancel.contains(r.getId());
            result.add(toView(r, actor, ctx, withEvents, decisions, targets, revisionByRequest, cancelTargets,
                    canCancel, notes.get(r.getId())));
        }
        return result;
    }

    /**
     * 申請1件の表示を作る。
     *
     * @param r                 申請
     * @param actor             見る社員
     * @param ctx               先に読んだ判定の情報（なければ null）
     * @param withEvents        履歴も読むか
     * @param decisions         承認・差戻しできるかを判定するか
     * @param targets           先に読んだ、修正の対象の記録
     * @param revisionByRequest 先に読んだ、確定した申請の修正の履歴
     * @param cancelTargets     先に読んだ、取消の申請が指す元の申請
     * @param canCancel         見ている人が、この申請の取消を申請できるか
     * @param compensatoryNote  代休と休日労働のひもづけの説明（なければ null）
     * @return 表示
     */
    private RequestView toView(AttendanceRequest r, Employee actor, ApproverResolver.Context ctx, boolean withEvents,
                               boolean decisions, Map<Long, WorkSession> targets,
                               Map<Long, WorkSessionRevision> revisionByRequest,
                               Map<Long, AttendanceRequest> cancelTargets, boolean canCancel,
                               String compensatoryNote) {
        boolean pending = r.getStatus() == RequestStatus.PENDING;
        ApproverResolver.Candidate viewer = decisions && pending
                ? approvers.qualificationOf(actor, r, r.currentStepEntity(), ctx).orElse(null) : null;
        boolean canDecide = viewer != null;
        String viewerCapacity = viewer == null ? null : capacity(viewer.mode(), viewer.actingFor());
        boolean canWithdraw = pending && r.getEmployee().getId().equals(actor.getId());
        String currentRecord = null;
        String currentRecordLabel = "いまの記録";
        if (r.getTargetSessionId() != null) {
            WorkSessionRevision rev = revisionByRequest.get(r.getId());
            if (rev != null) {
                // 確定したあとは、記録はすでに直っているので、直す前の値を履歴から出す
                currentRecordLabel = "直す前の記録";
                currentRecord = range(rev.getBeforeClockIn(), rev.getBeforeClockOut());
            } else {
                WorkSession t = targets.get(r.getTargetSessionId());
                currentRecord = t == null ? "（記録が見つかりません）" : range(t.getClockIn(), t.getClockOut());
            }
        }
        String proposed;
        String summary;
        String targetSummary = null;
        switch (r.getType()) {
            case LEAVE -> {
                proposed = leaveText(r);
                summary = proposed;
            }
            case OVERTIME -> {
                proposed = OvertimeService.overtimeText(r, clock.getZone());
                summary = proposed;
            }
            case LEAVE_CANCEL, OVERTIME_CANCEL -> {
                AttendanceRequest target = cancelTargets.get(r.getTargetRequestId());
                targetSummary = target == null ? "（取り消す申請が見つかりません）"
                        : target.getType() == RequestType.LEAVE ? leaveText(target)
                        : OvertimeService.overtimeText(target, clock.getZone());
                proposed = targetSummary;
                summary = r.getType().getLabel() + "：" + targetSummary;
            }
            default -> {
                proposed = range(r.getProposedClockIn(), r.getProposedClockOut());
                summary = (r.getTargetSessionId() == null ? "打刻漏れの追加：" : "記録の修正：") + proposed;
            }
        }
        List<RequestView.StepView> steps = r.getSteps().stream()
                .map(s -> new RequestView.StepView(s.getStepNo(), stepName(s), s.getStatus(), stepLabel(r, s),
                        s.getDecidedBy() == null ? null : s.getDecidedBy().getName(),
                        s.getDecidedAt() == null ? null : format(s.getDecidedAt()), s.getComment(),
                        capacity(s.getActedAs(), s.getActedFor())))
                .toList();
        String currentLabel = null;
        if (pending) {
            RequestStep cur = r.currentStepEntity();
            currentLabel = cur.getStepNo() + "次：" + cur.getResolver().getLabel();
        }
        List<RequestView.EventView> eventViews = List.of();
        if (withEvents) {
            eventViews = events.findByRequestIdOrderById(r.getId()).stream()
                    .map(e -> new RequestView.EventView(e.getAction().getLabel(), e.getStepNo(),
                            e.getActor() == null ? "システム" : e.getActor().getName(), format(e.getAt()),
                            e.getComment(), capacity(e.getActedAs(), e.getActedFor())))
                    .toList();
        }
        return new RequestView(r.getId(), r.getVersion(), r.getType(), r.getStatus(),
                r.getEmployee().getEmployeeNo(), r.getEmployee().getName(), r.getReason(), summary, currentRecord,
                currentRecordLabel, proposed, format(r.getCreatedAt()), r.getCurrentStep(), currentLabel, canDecide,
                canWithdraw, viewerCapacity, r.getTargetRequestId(), targetSummary, r.getCancelledById() != null,
                canCancel, steps, eventViews, withEvents ? punchCheck(r) : null, compensatoryNote);
    }

    /**
     * 時間外・休日労働の申請と、申請者の打刻の照合の表示を作る。承認の判断の材料で、申請は断らない。
     * 取り消された・差し戻された・取り下げられた申請と、まだ終わっていない申請（事前、勤務の途中）は出さない
     * （打刻がなくて当然なため）。
     *
     * @param r 申請
     * @return 表示（出さないときは null）
     */
    private String punchCheck(AttendanceRequest r) {
        if (r.getType() != RequestType.OVERTIME || r.getCancelledById() != null
                || (r.getStatus() != RequestStatus.PENDING && r.getStatus() != RequestStatus.APPROVED)
                || r.getOvertimeEnd().isAfter(clock.instant())) {
            return null;
        }
        List<Interval> punches = sessions.findClosedOverlapping(r.getEmployee().getId(), r.getOvertimeStart(),
                r.getOvertimeEnd()).stream().map(s -> new Interval(s.getClockIn(), s.getClockOut())).toList();
        int uncovered = PunchCoverage.uncoveredMinutes(r.getOvertimeStart(), r.getOvertimeEnd(), punches);
        return uncovered == 0 ? "申請の時間帯の全部が、打刻で覆われています。"
                : "打刻で覆われない分が" + uncovered + "分あります（打刻がない、または打刻の時間が足りません。"
                + "退勤していない記録は含みません）。";
    }

    /**
     * 見ている人が、この申請を（取消の申請の対象として）取り消せる候補か。本人の、確定した、取り消されていない
     * 休暇・時間外・休日労働。
     * 申請中の取消があるかは、別にまとめて調べる。
     *
     * @param r     申請
     * @param actor 見る社員
     * @return 候補なら true
     */
    private static boolean isCancellable(AttendanceRequest r, Employee actor) {
        return r.getType().cancelType() != null && r.getStatus() == RequestStatus.APPROVED
                && r.getCancelledById() == null && r.getEmployee().getId().equals(actor.getId());
    }

    /**
     * 休暇の内容の表示（例：「年次有給休暇 2026/12/28〜2026/12/29（2日）」「欠勤 2026/12/28 午前休（0.5日）」）。
     *
     * @param r 休暇の申請
     * @return 表示
     */
    static String leaveText(AttendanceRequest r) {
        DateTimeFormatter day = DateTimeFormatter.ofPattern("yyyy/M/d");
        String start = r.getLeaveStart().format(day);
        String period = r.getLeaveStart().equals(r.getLeaveEnd()) ? start : start + "〜" + r.getLeaveEnd().format(day);
        String unit = r.getLeaveUnit().isHalf() ? " " + r.getLeaveUnit().getLabel() : "";
        return r.getLeaveKind().getLabel() + " " + period + unit + "（"
                + r.getLeaveDays().stripTrailingZeros().toPlainString() + "日）";
    }

    /**
     * 操作した人の資格の表示を返す。本来の承認者は、表示しない（null）。
     *
     * @param mode      資格
     * @param actingFor 代理のとき、代わった相手
     * @return 「代理（○○さんの代わり）」「代行」。本来の承認者なら null
     */
    private static String capacity(ApprovalMode mode, Employee actingFor) {
        return switch (mode) {
            case SELF -> null;
            case DELEGATE -> "代理（" + (actingFor == null ? "" : actingFor.getName() + "さんの代わり") + "）";
            case PROXY -> "代行";
        };
    }

    /**
     * 段の状態の表示。申請が終わっているのに、承認待ち・待機中のままの段は、「未処理」と表示する。
     *
     * @param r 申請
     * @param s 段
     * @return 表示
     */
    private static String stepLabel(AttendanceRequest r, RequestStep s) {
        boolean open = s.getStatus() == StepStatus.WAITING || s.getStatus() == StepStatus.PENDING;
        return open && r.getStatus() != RequestStatus.PENDING ? "未処理" : s.getStatus().getLabel();
    }

    /**
     * 段の表示名（「1次：直属の上長」）を返す。
     *
     * @param s 段
     * @return 名前
     */
    private static String stepName(RequestStep s) {
        return s.getStepNo() + "次：" + s.getResolver().getLabel();
    }

    /**
     * 出勤〜退勤の表示を返す。
     *
     * @param in  出勤
     * @param out 退勤（なければ勤務中）
     * @return 「yyyy-MM-dd HH:mm 〜 yyyy-MM-dd HH:mm」
     */
    private String range(Instant in, Instant out) {
        return format(in) + " 〜 " + (out == null ? "勤務中" : format(out));
    }

    /**
     * 時刻を日本時間の文字列にする。
     *
     * @param t 時刻
     * @return 「yyyy-MM-dd HH:mm」
     */
    private String format(Instant t) {
        return LocalDateTime.ofInstant(t, clock.getZone()).format(DATE_TIME);
    }
}
