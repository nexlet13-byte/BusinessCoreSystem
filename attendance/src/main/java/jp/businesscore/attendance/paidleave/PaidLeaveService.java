package jp.businesscore.attendance.paidleave;

import java.math.BigDecimal;
import java.time.Clock;
import java.time.Duration;
import java.time.LocalDate;
import java.time.temporal.ChronoUnit;
import java.util.ArrayList;
import java.util.Comparator;
import java.util.HashMap;
import java.util.HashSet;
import java.util.List;
import java.util.Map;
import java.util.Set;
import java.util.stream.Collectors;
import jp.businesscore.attendance.common.BusinessRuleException;
import jp.businesscore.attendance.common.NotFoundException;
import jp.businesscore.attendance.employee.Employee;
import jp.businesscore.attendance.employee.EmployeeRepository;
import jp.businesscore.attendance.paidleave.PaidLeaveLedger.GrantRow;
import jp.businesscore.attendance.paidleave.PaidLeaveLedger.LeaveRow;
import jp.businesscore.attendance.paidleave.PaidLeaveLedger.Use;
import jp.businesscore.attendance.request.AttendanceRequest;
import jp.businesscore.attendance.request.RequestRepository;
import jp.businesscore.attendance.request.RequestStatus;
import org.springframework.dao.DataIntegrityViolationException;
import org.springframework.stereotype.Service;
import org.springframework.transaction.annotation.Transactional;

/**
 * 年次有給休暇の付与・残日数・年5日の取得義務（J3d）。
 *
 * <p>付与は、管理者が候補を確認して実行する（出勤率8割の判断は人が行う）。残日数は、付与の記録と、
 * 申請中か承認済みの年次有給休暇から、そのつど計算する（残日数そのものは保存しない）。
 */
@Service
@Transactional
public class PaidLeaveService {

    /** 年5日の期限が近いとみなす日数（期限までこの日数以内）。確認せずに置いた初期値。 */
    public static final int NEAR_DEADLINE_DAYS = 90;

    /** 手動の付与の日数の上限。 */
    private static final BigDecimal MAX_MANUAL_DAYS = new BigDecimal("40");

    /** 理由・メモの最大の長さ。 */
    private static final int MAX_NOTE_LENGTH = 200;

    /** 入社日として受け付ける最も古い日。 */
    private static final LocalDate EARLIEST_HIRED_ON = LocalDate.of(1950, 1, 1);

    /** 付与のリポジトリ。 */
    private final PaidLeaveGrantRepository grants;

    /** 社員のリポジトリ。 */
    private final EmployeeRepository employees;

    /** 申請のリポジトリ。 */
    private final RequestRepository requests;

    /** 時計。 */
    private final Clock clock;

    /**
     * サービスを作る。
     *
     * @param grants    付与のリポジトリ
     * @param employees 社員のリポジトリ
     * @param requests  申請のリポジトリ
     * @param clock     時計
     */
    public PaidLeaveService(PaidLeaveGrantRepository grants, EmployeeRepository employees,
                            RequestRepository requests, Clock clock) {
        this.grants = grants;
        this.employees = employees;
        this.requests = requests;
        this.clock = clock;
    }

    /**
     * 付与の候補（まだ付与の記録がない基準日）。
     *
     * @param employeeId     社員の主キー
     * @param employeeNo     社員番号
     * @param employeeName   氏名
     * @param hiredOn        入社日
     * @param grantedOn      基準日
     * @param serviceMonths  継続勤務の月数
     * @param days           付与する日数（法定の表から計算）
     * @param nearby         基準日の前後1年以内にある、有効な付与（二重付与の確認用。入社日を訂正した、前倒しで付与した、などで出る）
     */
    public record Candidate(Long employeeId, String employeeNo, String employeeName, LocalDate hiredOn,
                            LocalDate grantedOn, int serviceMonths, BigDecimal days, List<NearbyGrant> nearby) {

        /**
         * 継続勤務を、画面に出す文字にする（月数は 6、18、30、… なので、6か月、1年6か月、2年6か月、…になる）。
         *
         * @return 文字
         */
        public String serviceLabel() {
            int years = serviceMonths / 12;
            return years == 0 ? "6か月" : years + "年6か月";
        }
    }

    /**
     * 候補の近くにある、有効な付与。
     *
     * @param grantedOn 基準日
     * @param days      日数
     */
    public record NearbyGrant(LocalDate grantedOn, BigDecimal days) {
    }

    /**
     * 付与する候補の指定（社員と基準日。日数は、サービスが計算し直す）。
     *
     * @param employeeId 社員の主キー
     * @param grantedOn  基準日
     */
    public record CandidateKey(Long employeeId, LocalDate grantedOn) {
    }

    /**
     * 付与1件と、そこから使った日数。
     *
     * @param grant     付与
     * @param used      使った日数
     * @param remaining 残り
     * @param valid     今日、使える有効期間内か
     * @param uses      差し引かれた休暇（開始日の順。管理簿の「時季」）
     */
    public record GrantLine(PaidLeaveGrant grant, BigDecimal used, BigDecimal remaining, boolean valid,
                            List<Use> uses) {
    }

    /**
     * 年5日の取得義務の状況（付与日数が10日以上の付与の、基準日から1年）。
     *
     * @param grantedOn 基準日
     * @param deadline  期限（基準日から1年の最後の日）
     * @param taken     期間に取得した日数（承認済みの年次有給。半日は0.5）
     * @param shortage  あと必要な日数（5日に満たない分。満たしていれば 0）
     * @param near      未達で、期限が近いか（{@link #NEAR_DEADLINE_DAYS} 日以内）
     */
    public record FiveDay(LocalDate grantedOn, LocalDate deadline, BigDecimal taken, BigDecimal shortage,
                          boolean near) {
    }

    /**
     * 年5日の未達の社員の1行（管理者の一覧用）。
     *
     * @param employeeId   社員の主キー
     * @param employeeNo   社員番号
     * @param employeeName 氏名
     * @param fiveDay      年5日の状況
     */
    public record FiveDayRow(Long employeeId, String employeeNo, String employeeName, FiveDay fiveDay) {
    }

    /**
     * 社員の有給の状況（本人の画面・管理者の社員ごとの画面用）。
     *
     * @param employeeId     社員の主キー
     * @param employeeNo     社員番号
     * @param employeeName   氏名
     * @param hiredOn        入社日（未登録なら null）
     * @param lines          付与ごとの状況（基準日の新しい順。取り消した付与は含まない）
     * @param remainingToday 今日、使える残日数（有効期間内の付与の残りの合計）
     * @param uncovered      付与を超えて取っている日数
     * @param fiveDays       年5日の状況（10日以上の付与の、いま基準日から1年の中にあるもの。期限の早い順。なければ空）
     */
    public record Status(Long employeeId, String employeeNo, String employeeName, LocalDate hiredOn,
                         List<GrantLine> lines, BigDecimal remainingToday, BigDecimal uncovered, List<FiveDay> fiveDays) {
    }

    /**
     * 付与の候補を返す（入社日が登録された有効な社員の、基準日が今日以前で、時効にかかっていない、付与の記録がない基準日）。
     * 日数は、勤務区分と継続勤務の月数から、法定の表で計算する。
     *
     * @return 候補の一覧（社員番号、基準日の順）
     */
    @Transactional(readOnly = true)
    public List<Candidate> candidates() {
        LocalDate today = LocalDate.now(clock);
        List<Employee> targets = employees.findByActiveTrueAndHiredOnIsNotNullOrderByEmployeeNo();
        if (targets.isEmpty()) {
            return List.of();
        }
        Map<Long, Set<LocalDate>> recorded = new HashMap<>();
        Map<Long, List<PaidLeaveGrant>> activeBy = new HashMap<>();
        for (PaidLeaveGrant g : grants.findAllByEmployees(targets.stream().map(Employee::getId).toList())) {
            recorded.computeIfAbsent(g.getEmployee().getId(), k -> new HashSet<>()).add(g.getGrantedOn());
            if (!g.isRevoked()) {
                activeBy.computeIfAbsent(g.getEmployee().getId(), k -> new ArrayList<>()).add(g);
            }
        }
        List<Candidate> result = new ArrayList<>();
        for (Employee e : targets) {
            int weeklyDays = PaidLeaveRules.weeklyDays(e.getWorkPattern());
            Duration weeklyHours = PaidLeaveRules.weeklyHours(e.getWorkPattern());
            Set<LocalDate> done = recorded.getOrDefault(e.getId(), Set.of());
            for (int n = 0; !PaidLeaveRules.grantDate(e.getHiredOn(), n).isAfter(today); n++) {
                LocalDate on = PaidLeaveRules.grantDate(e.getHiredOn(), n);
                int months = PaidLeaveRules.serviceMonths(n);
                BigDecimal days = PaidLeaveRules.grantDays(weeklyDays, weeklyHours, months);
                boolean alive = PaidLeaveRules.expiresOn(on).isAfter(today);
                if (alive && !done.contains(on) && days.signum() > 0) {
                    List<NearbyGrant> nearby = activeBy.getOrDefault(e.getId(), List.of()).stream()
                            .filter(g -> g.getGrantedOn().isAfter(on.minusYears(1))
                                    && g.getGrantedOn().isBefore(on.plusYears(1)))
                            .sorted(Comparator.comparing(PaidLeaveGrant::getGrantedOn))
                            .map(g -> new NearbyGrant(g.getGrantedOn(), g.getDays())).toList();
                    result.add(new Candidate(e.getId(), e.getEmployeeNo(), e.getName(), e.getHiredOn(), on, months,
                            days, nearby));
                }
            }
        }
        return result;
    }

    /**
     * 選ばれた候補を付与する。日数は、候補から計算し直す（画面の値は使わない）。
     * 候補でないもの（すでに付与済み・取消済み、時効にかかっているなど）は付与しない。
     *
     * @param keys             付与する候補（社員と基準日）
     * @param actingEmployeeNo 実行する管理者の社員番号
     * @return 付与した件数
     * @throws BusinessRuleException 1件も付与できなかったとき、同時に付与されたとき
     */
    public int grantCandidates(List<CandidateKey> keys, String actingEmployeeNo) {
        if (keys == null || keys.isEmpty()) {
            throw new BusinessRuleException("付与する人を選んでください。");
        }
        Employee admin = requireEmployee(actingEmployeeNo);
        Set<CandidateKey> wanted = new HashSet<>(keys);
        int count = 0;
        try {
            for (Candidate c : candidates()) {
                if (!wanted.contains(new CandidateKey(c.employeeId(), c.grantedOn()))) {
                    continue;
                }
                Employee target = employees.getReferenceById(c.employeeId());
                grants.saveAndFlush(PaidLeaveGrant.auto(target, c.grantedOn(), c.days(), c.serviceMonths(), admin,
                        clock.instant()));
                count++;
            }
        } catch (DataIntegrityViolationException e) {
            throw new BusinessRuleException("同じ基準日の付与が、同時に実行されました。開き直してからやり直してください。");
        }
        if (count == 0) {
            throw new BusinessRuleException("付与できる候補がありません（すでに付与されているかもしれません）。開き直してください。");
        }
        return count;
    }

    /**
     * 日付と日数を指定して付与する（前倒し付与・繰越の移行・特別な付与）。
     *
     * @param employeeId       社員の主キー
     * @param grantedOn        基準日（入社日以後、今日まで）
     * @param days             日数（0.5日単位、0より大きく40日まで）
     * @param note             理由（必須）
     * @param actingEmployeeNo 実行する管理者の社員番号
     * @return 付与
     * @throws BusinessRuleException 入力が規則に反するとき
     */
    public PaidLeaveGrant grantManually(Long employeeId, LocalDate grantedOn, BigDecimal days, String note,
                                        String actingEmployeeNo) {
        Employee admin = requireEmployee(actingEmployeeNo);
        Employee target = employees.findById(employeeId)
                .orElseThrow(() -> new NotFoundException("社員 " + employeeId));
        if (target.getHiredOn() == null) {
            throw new BusinessRuleException("先に、入社日を登録してください。");
        }
        if (grantedOn == null) {
            throw new BusinessRuleException("基準日を入力してください。");
        }
        if (grantedOn.isBefore(target.getHiredOn())) {
            throw new BusinessRuleException("基準日は、入社日より前にできません。");
        }
        if (grantedOn.isAfter(LocalDate.now(clock))) {
            throw new BusinessRuleException("基準日は、今日より後にできません。");
        }
        if (days == null || days.signum() <= 0 || days.compareTo(MAX_MANUAL_DAYS) > 0
                || days.multiply(BigDecimal.valueOf(2)).stripTrailingZeros().scale() > 0) {
            throw new BusinessRuleException("日数は、0.5日単位で、0より大きく" + MAX_MANUAL_DAYS + "日までにしてください。");
        }
        String text = note == null ? "" : note.strip();
        if (text.isEmpty() || text.length() > MAX_NOTE_LENGTH) {
            throw new BusinessRuleException("理由は1〜" + MAX_NOTE_LENGTH + "文字で入力してください。");
        }
        try {
            return grants.saveAndFlush(PaidLeaveGrant.manual(target, grantedOn, days, text, admin, clock.instant()));
        } catch (DataIntegrityViolationException e) {
            throw new BusinessRuleException("この基準日の付与は、すでにあります。");
        }
    }

    /**
     * 付与を取り消す。その付与から差し引かれた休暇があるときは、先にその休暇を取り消してもらう。
     *
     * @param grantId          付与の主キー
     * @param actingEmployeeNo 実行する管理者の社員番号
     * @throws BusinessRuleException すでに取り消されているとき、差し引かれた休暇があるとき
     */
    public void revoke(Long grantId, String actingEmployeeNo) {
        Employee admin = requireEmployee(actingEmployeeNo);
        PaidLeaveGrant g = grants.findWithEmployeeById(grantId)
                .orElseThrow(() -> new NotFoundException("付与 " + grantId));
        // 同じ社員の休暇の申請と直列にする（取消の判定と、申請の残日数の検査が行き違わないように）
        employees.lockByEmployeeNo(g.getEmployee().getEmployeeNo());
        if (g.isRevoked()) {
            throw new BusinessRuleException("すでに取り消されています。");
        }
        Status status = status(g.getEmployee());
        GrantLine line = status.lines().stream().filter(l -> l.grant().getId().equals(g.getId())).findFirst()
                .orElseThrow();
        if (line.used().signum() > 0) {
            throw new BusinessRuleException("この付与から差し引かれた休暇があります。先に、その休暇を取り消してください。");
        }
        g.revoke(admin, clock.instant());
    }

    /**
     * 入社日を登録・変更する（空にすれば、有給の管理の対象から外れる。付与済みの記録は変わらない）。
     *
     * @param employeeId 社員の主キー
     * @param hiredOn    入社日（なければ null）
     * @return 入社日を変えて、有効な付与の記録がある（付与の候補がずれうる）なら true
     * @throws BusinessRuleException 日付が範囲外のとき
     */
    public boolean setHiredOn(Long employeeId, LocalDate hiredOn) {
        Employee e = employees.findById(employeeId).orElseThrow(() -> new NotFoundException("社員 " + employeeId));
        if (hiredOn != null && (hiredOn.isBefore(EARLIEST_HIRED_ON)
                || hiredOn.isAfter(LocalDate.now(clock).plusYears(1)))) {
            throw new BusinessRuleException("入社日は、" + EARLIEST_HIRED_ON.getYear() + "年から、1年先までの日付にしてください。");
        }
        boolean changed = e.getHiredOn() != null && !e.getHiredOn().equals(hiredOn);
        e.assignHiredOn(hiredOn);
        return changed && !grants.findActiveByEmployee(employeeId).isEmpty();
    }

    /**
     * 年次有給休暇の申請が、残日数で足りるかを確かめる。入社日が登録されていない社員は検査しない。
     * 申請を足したあとの「付与を超えた日数」が、足す前より増えるなら断る
     * （すでに超えている分は、既存のデータなので責めない）。
     *
     * @param applicant 申請者
     * @param start     休暇の開始日
     * @param days      申請の日数
     * @throws BusinessRuleException 残日数が足りないとき
     */
    @Transactional(readOnly = true)
    public void requireEnough(Employee applicant, LocalDate start, BigDecimal days) {
        if (applicant.getHiredOn() == null) {
            return;
        }
        List<GrantRow> rows = grants.findActiveByEmployee(applicant.getId()).stream().map(PaidLeaveService::row)
                .toList();
        List<LeaveRow> leaves = requests.findActivePaidLeaves(List.of(applicant.getId())).stream()
                .map(PaidLeaveService::row).collect(Collectors.toCollection(ArrayList::new));
        BigDecimal before = PaidLeaveLedger.allocate(rows, leaves).uncovered();
        leaves.add(new LeaveRow(Long.MAX_VALUE, start, start, days, true));
        BigDecimal shortage = PaidLeaveLedger.allocate(rows, leaves).uncovered().subtract(before);
        if (shortage.signum() > 0) {
            throw new BusinessRuleException("年次有給休暇の残日数が足りません（残 " + text(days.subtract(shortage))
                    + "日、申請 " + text(days) + "日）。");
        }
    }

    /**
     * 本人の有給の状況を返す。
     *
     * @param employeeNo 社員番号
     * @return 状況
     * @throws NotFoundException 社員がいないとき
     */
    @Transactional(readOnly = true)
    public Status statusOf(String employeeNo) {
        return status(requireEmployee(employeeNo));
    }

    /**
     * 社員の有給の状況を返す（管理者の社員ごとの画面用）。
     *
     * @param employeeId 社員の主キー
     * @return 状況
     * @throws NotFoundException 社員がいないとき
     */
    @Transactional(readOnly = true)
    public Status statusById(Long employeeId) {
        return status(employees.findById(employeeId).orElseThrow(() -> new NotFoundException("社員 " + employeeId)));
    }

    /**
     * 社員の付与を、取り消したものも含めて、新しい順に返す（年次有給休暇管理簿の付与の欄）。
     *
     * @param employeeId 社員の主キー
     * @return 付与の一覧
     */
    @Transactional(readOnly = true)
    public List<PaidLeaveGrant> history(Long employeeId) {
        return grants.findByEmployee_IdOrderByGrantedOnDescIdDesc(employeeId);
    }

    /**
     * 年5日の取得義務を満たしていない社員を、期限の近い順に返す（入社日が登録された有効な社員のうち、
     * 10日以上の付与が今の1年に当たる人。社員の件数で問い合わせが増えない）。
     *
     * @return 未達の社員の一覧
     */
    @Transactional(readOnly = true)
    public List<FiveDayRow> fiveDayShortfalls() {
        LocalDate today = LocalDate.now(clock);
        List<Employee> targets = employees.findByActiveTrueAndHiredOnIsNotNullOrderByEmployeeNo();
        if (targets.isEmpty()) {
            return List.of();
        }
        List<Long> ids = targets.stream().map(Employee::getId).toList();
        Map<Long, List<PaidLeaveGrant>> grantsBy = grants.findActiveByEmployees(ids).stream()
                .collect(Collectors.groupingBy(g -> g.getEmployee().getId()));
        Map<Long, List<AttendanceRequest>> leavesBy = requests.findActivePaidLeaves(ids).stream()
                .collect(Collectors.groupingBy(r -> r.getEmployee().getId()));
        List<FiveDayRow> rows = new ArrayList<>();
        for (Employee e : targets) {
            for (FiveDay f : fiveDays(grantsBy.getOrDefault(e.getId(), List.of()),
                    leavesBy.getOrDefault(e.getId(), List.of()), today)) {
                if (f.shortage().signum() > 0) {
                    rows.add(new FiveDayRow(e.getId(), e.getEmployeeNo(), e.getName(), f));
                }
            }
        }
        rows.sort(Comparator.comparing((FiveDayRow r) -> r.fiveDay().deadline()).thenComparing(FiveDayRow::employeeNo));
        return rows;
    }

    /**
     * 社員の有給の状況を作る。
     *
     * @param e 社員
     * @return 状況
     */
    private Status status(Employee e) {
        LocalDate today = LocalDate.now(clock);
        List<PaidLeaveGrant> active = grants.findActiveByEmployee(e.getId());
        List<AttendanceRequest> leaves = requests.findActivePaidLeaves(List.of(e.getId()));
        PaidLeaveLedger.Result result = PaidLeaveLedger.allocate(
                active.stream().map(PaidLeaveService::row).toList(),
                leaves.stream().map(PaidLeaveService::row).toList());
        List<GrantLine> lines = new ArrayList<>();
        BigDecimal remainingToday = BigDecimal.ZERO;
        for (PaidLeaveGrant g : active) {
            BigDecimal used = result.used(g.getId());
            BigDecimal remaining = g.getDays().subtract(used);
            boolean valid = !g.getGrantedOn().isAfter(today) && g.getExpiresOn().isAfter(today);
            if (valid) {
                remainingToday = remainingToday.add(remaining);
            }
            lines.add(new GrantLine(g, used, remaining, valid, result.usesByGrant().get(g.getId())));
        }
        lines.sort(Comparator.comparing((GrantLine l) -> l.grant().getGrantedOn()).reversed()
                .thenComparing(l -> l.grant().getId(), Comparator.reverseOrder()));
        return new Status(e.getId(), e.getEmployeeNo(), e.getName(), e.getHiredOn(), lines, remainingToday,
                result.uncovered(), fiveDays(active, leaves, today));
    }

    /**
     * 今日が基準日から1年の中にある、10日以上の付与のそれぞれについて、年5日の状況を返す
     * （付与が重なっていれば、それぞれの期間で5日が要る。期間の按分はしない）。
     * 取得に数えるのは、期間の中に開始する、承認済みの年次有給休暇だけ（申請中・特別休暇・欠勤・代休・取り消された休暇は数えない）。
     * 付与が10日未満のものは、合計しても判定しない（分割した前倒し付与の合計は見ない）。
     *
     * @param active 社員の、取り消されていない付与
     * @param leaves 社員の、申請中か承認済みの年次有給休暇
     * @param today  今日
     * @return 状況（期限の早い順。対象がなければ空）
     */
    private static List<FiveDay> fiveDays(List<PaidLeaveGrant> active, List<AttendanceRequest> leaves,
                                          LocalDate today) {
        List<FiveDay> result = new ArrayList<>();
        for (PaidLeaveGrant g : active) {
            LocalDate from = g.getGrantedOn();
            LocalDate until = PaidLeaveRules.fiveDayPeriodEnd(from);
            boolean target = g.getDays().compareTo(PaidLeaveRules.FIVE_DAY_TARGET_GRANT) >= 0
                    && !from.isAfter(today) && until.isAfter(today);
            if (!target) {
                continue;
            }
            BigDecimal taken = leaves.stream().filter(r -> r.getStatus() == RequestStatus.APPROVED)
                    .filter(r -> !r.getLeaveStart().isBefore(from) && r.getLeaveStart().isBefore(until))
                    .map(AttendanceRequest::getLeaveDays).reduce(BigDecimal.ZERO, BigDecimal::add);
            BigDecimal shortage = PaidLeaveRules.FIVE_DAYS.subtract(taken).max(BigDecimal.ZERO);
            LocalDate deadline = until.minusDays(1);
            boolean near = shortage.signum() > 0 && ChronoUnit.DAYS.between(today, deadline) <= NEAR_DEADLINE_DAYS;
            result.add(new FiveDay(from, deadline, taken, shortage, near));
        }
        result.sort(Comparator.comparing(FiveDay::deadline));
        return result;
    }

    /**
     * 付与を、計算用の行にする。
     *
     * @param g 付与
     * @return 行
     */
    private static GrantRow row(PaidLeaveGrant g) {
        return new GrantRow(g.getId(), g.getGrantedOn(), g.getExpiresOn(), g.getDays());
    }

    /**
     * 年次有給休暇の申請を、計算用の行にする。
     *
     * @param r 申請
     * @return 行
     */
    private static LeaveRow row(AttendanceRequest r) {
        return new LeaveRow(r.getId(), r.getLeaveStart(), r.getLeaveEnd(), r.getLeaveDays(),
                r.getStatus() == RequestStatus.PENDING);
    }

    /**
     * 社員番号で社員を探す。
     *
     * @param employeeNo 社員番号
     * @return 社員
     */
    private Employee requireEmployee(String employeeNo) {
        return employees.findByEmployeeNo(employeeNo)
                .orElseThrow(() -> new NotFoundException("社員が見つかりません: " + employeeNo));
    }

    /**
     * 日数を、末尾の 0 を除いて文字にする（1.0 → 1、1.5 → 1.5）。
     *
     * @param days 日数
     * @return 文字
     */
    public static String text(BigDecimal days) {
        return days.stripTrailingZeros().toPlainString();
    }
}
