package jp.businesscore.attendance;

import static org.assertj.core.api.Assertions.assertThat;
import static org.assertj.core.api.Assertions.assertThatThrownBy;

import java.math.BigDecimal;
import java.time.DayOfWeek;
import java.time.LocalDate;
import java.time.LocalTime;
import java.util.List;
import java.util.Set;
import jp.businesscore.attendance.common.BusinessRuleException;
import jp.businesscore.attendance.employee.Employee;
import jp.businesscore.attendance.employee.EmployeeService;
import jp.businesscore.attendance.employee.Role;
import jp.businesscore.attendance.paidleave.PaidLeaveGrant;
import jp.businesscore.attendance.paidleave.PaidLeaveGrantKind;
import jp.businesscore.attendance.paidleave.PaidLeaveService;
import jp.businesscore.attendance.paidleave.PaidLeaveService.Candidate;
import jp.businesscore.attendance.paidleave.PaidLeaveService.CandidateKey;
import jp.businesscore.attendance.paidleave.PaidLeaveService.Status;
import jp.businesscore.attendance.punch.PunchService;
import jp.businesscore.attendance.request.LeaveKind;
import jp.businesscore.attendance.request.LeaveService;
import jp.businesscore.attendance.request.LeaveUnit;
import jp.businesscore.attendance.request.RequestService;
import jp.businesscore.attendance.workpattern.WorkPattern;
import jp.businesscore.attendance.workpattern.WorkPatternRepository;
import jp.businesscore.attendance.workpattern.WorkPatternService;
import org.junit.jupiter.api.BeforeEach;
import org.junit.jupiter.api.Test;
import org.springframework.beans.factory.annotation.Autowired;
import org.springframework.boot.test.context.SpringBootTest;
import org.springframework.context.annotation.Import;

/** 年次有給休暇の付与の候補・付与・取消、残日数、申請時の検査、年5日の状況を確かめる（時計は 2026-12-25 に固定）。 */
@SpringBootTest
@Import({PostgresTestConfig.class, MutableClock.Config.class, TestRoutes.Config.class})
class PaidLeaveServiceTest {

    /** 年次有給休暇のサービス。 */
    @Autowired
    private PaidLeaveService paid;

    /** 取消のサービス。 */
    @Autowired
    private jp.businesscore.attendance.request.CancelService cancels;

    /** SQL を直接流すためのもの。 */
    @Autowired
    private org.springframework.jdbc.core.JdbcTemplate jdbc;

    /** 休暇のサービス。 */
    @Autowired
    private LeaveService leaves;

    /** 申請のサービス。 */
    @Autowired
    private RequestService requests;

    /** 社員のサービス。 */
    @Autowired
    private EmployeeService employeeService;

    /** 打刻のサービス。 */
    @Autowired
    private PunchService punch;

    /** 勤務区分のリポジトリ。 */
    @Autowired
    private WorkPatternRepository patterns;

    /** 勤務区分のサービス。 */
    @Autowired
    private WorkPatternService patternService;

    /** 動かせる時計。 */
    @Autowired
    private MutableClock clock;

    /** 補助。 */
    private RequestFixtures fx;

    /** 付与を実行する管理者。 */
    private Employee admin;

    /** 申請者の上長。 */
    private Employee boss;

    /** 申請者。 */
    private Employee e;

    /** 試験ごとに、時計を決め、社員を作る。 */
    @BeforeEach
    void setUp() {
        fx = new RequestFixtures(employeeService, patterns, punch, clock);
        clock.set(2026, 12, 25, 12, 0);
        admin = fx.employee(Role.ADMIN, null);
        boss = fx.employee(Role.APPROVER, null);
        e = fx.employee(Role.EMPLOYEE, boss);
    }

    /**
     * 社員の付与の候補だけを取り出す（他の試験の社員は除く）。
     *
     * @param who 社員
     * @return 候補（基準日の順）
     */
    private List<Candidate> candidatesOf(Employee who) {
        return paid.candidates().stream().filter(c -> c.employeeId().equals(who.getId())).toList();
    }

    /**
     * 社員の入社日を登録し、いまある候補をすべて付与する。
     *
     * @param who     社員
     * @param hiredOn 入社日
     */
    private void hireAndGrantAll(Employee who, LocalDate hiredOn) {
        employeeService.setHiredOn(who.getId(), hiredOn);
        List<CandidateKey> keys = candidatesOf(who).stream()
                .map(c -> new CandidateKey(c.employeeId(), c.grantedOn())).toList();
        paid.grantCandidates(keys, admin.getEmployeeNo());
    }

    /**
     * 年次有給休暇を申請し、上長が承認する。
     *
     * @param unit  単位
     * @param start 開始日
     * @param end   終了日
     * @return 申請の主キー
     */
    private Long approvedLeave(LeaveUnit unit, LocalDate start, LocalDate end) {
        Long id = leaves.submit(e.getEmployeeNo(), LeaveKind.PAID, unit, start, end, "私用");
        requests.approve(id, requests.get(id, boss.getEmployeeNo()).version(), boss.getEmployeeNo(), null);
        return id;
    }

    /** 基準日（入社日の6か月後）が来た社員が候補になり、日数は通常の表で10日。まだ来ていない社員・入社日がない社員は出ない。 */
    @Test
    void candidateAppearsWhenGrantDateIsReached() {
        employeeService.setHiredOn(e.getId(), LocalDate.of(2026, 6, 25));
        assertThat(candidatesOf(e)).hasSize(1);
        Candidate c = candidatesOf(e).get(0);
        assertThat(c.grantedOn()).isEqualTo(LocalDate.of(2026, 12, 25));
        assertThat(c.serviceMonths()).isEqualTo(6);
        assertThat(c.serviceLabel()).isEqualTo("6か月");
        assertThat(c.days()).isEqualByComparingTo("10");
        assertThat(c.hiredOn()).isEqualTo(LocalDate.of(2026, 6, 25));

        employeeService.setHiredOn(e.getId(), LocalDate.of(2026, 6, 26));
        assertThat(candidatesOf(e)).isEmpty();
        employeeService.setHiredOn(e.getId(), null);
        assertThat(candidatesOf(e)).isEmpty();
    }

    /** 過去の基準日が複数あれば、時効にかかっていないものだけが候補になる（日数は継続勤務に応じて増える）。 */
    @Test
    void onlyUnexpiredGrantDatesAreCandidates() {
        // 基準日：2023/6/1（消滅 2025/6/1）、2024/6/1（消滅 2026/6/1）、2025/6/1（12日）、2026/6/1（14日）
        employeeService.setHiredOn(e.getId(), LocalDate.of(2022, 12, 1));
        List<Candidate> list = candidatesOf(e);
        assertThat(list).extracting(Candidate::grantedOn)
                .containsExactly(LocalDate.of(2025, 6, 1), LocalDate.of(2026, 6, 1));
        assertThat(list).extracting(Candidate::serviceLabel).containsExactly("2年6か月", "3年6か月");
        assertThat(list).extracting(Candidate::days).usingElementComparator(BigDecimal::compareTo)
                .containsExactly(new BigDecimal("12"), new BigDecimal("14"));
    }

    /** 基準日の当日に消滅する付与は候補にならず、前日までなら候補になる。 */
    @Test
    void grantExpiringTodayIsNotCandidate() {
        // 基準日 2024/12/25 は、消滅が 2026/12/25（今日）なので候補にならない（2025/12/25・2026/12/25 は候補）
        employeeService.setHiredOn(e.getId(), LocalDate.of(2024, 6, 25));
        assertThat(candidatesOf(e)).extracting(Candidate::grantedOn)
                .containsExactly(LocalDate.of(2025, 12, 25), LocalDate.of(2026, 12, 25));
        // 基準日 2024/12/26 は、消滅が 2026/12/26（明日）なので、まだ候補になる
        employeeService.setHiredOn(e.getId(), LocalDate.of(2024, 6, 26));
        assertThat(candidatesOf(e)).extracting(Candidate::grantedOn)
                .containsExactly(LocalDate.of(2024, 12, 26), LocalDate.of(2025, 12, 26));
    }

    /** 無効な社員は候補に出ない。 */
    @Test
    void inactiveEmployeeIsNotCandidate() {
        employeeService.setHiredOn(e.getId(), LocalDate.of(2026, 6, 1));
        assertThat(candidatesOf(e)).hasSize(1);
        employeeService.setActive(e.getId(), false, admin.getEmployeeNo());
        assertThat(candidatesOf(e)).isEmpty();
    }

    /** 週4日・1日6時間（比例付与の対象）の社員は、表の比例の行で計算される。 */
    @Test
    void proportionalPatternGetsSmallerGrant() {
        WorkPattern p = patternService.create(TestSupport.uniqueName("週4"), LocalTime.of(9, 0), LocalTime.of(15, 0), 0,
                Set.of(DayOfWeek.SATURDAY, DayOfWeek.WEDNESDAY), DayOfWeek.SUNDAY);
        Employee part = employeeService.register(TestSupport.uniqueEmployeeNo(),
                new EmployeeService.Details("週4", Role.EMPLOYEE, p.getId(), null), "password-1");
        employeeService.setHiredOn(part.getId(), LocalDate.of(2026, 6, 1));
        assertThat(candidatesOf(part)).singleElement().satisfies(c -> assertThat(c.days()).isEqualByComparingTo("7"));
    }

    /** 選んだ候補だけが付与される。付与済みの基準日は、もう候補に出ず、同じ指定を実行し直しても重ならない。 */
    @Test
    void grantsOnlyChosenCandidates() {
        Employee other = fx.employee(Role.EMPLOYEE, boss);
        employeeService.setHiredOn(e.getId(), LocalDate.of(2026, 6, 1));
        employeeService.setHiredOn(other.getId(), LocalDate.of(2026, 6, 1));
        Candidate mine = candidatesOf(e).get(0);

        int n = paid.grantCandidates(List.of(new CandidateKey(mine.employeeId(), mine.grantedOn())),
                admin.getEmployeeNo());

        assertThat(n).isEqualTo(1);
        assertThat(candidatesOf(e)).isEmpty();
        assertThat(candidatesOf(other)).hasSize(1);
        List<PaidLeaveGrant> history = paid.history(e.getId());
        assertThat(history).singleElement().satisfies(g -> {
            assertThat(g.getDays()).isEqualByComparingTo("10");
            assertThat(g.getKind()).isEqualTo(PaidLeaveGrantKind.AUTO);
            assertThat(g.getServiceMonths()).isEqualTo(6);
            assertThat(g.getExpiresOn()).isEqualTo(LocalDate.of(2028, 12, 1));
            assertThat(g.getCreatedBy().getEmployeeNo()).isEqualTo(admin.getEmployeeNo());
        });
        assertThat(paid.history(other.getId())).isEmpty();
        assertThatThrownBy(() -> paid.grantCandidates(List.of(new CandidateKey(mine.employeeId(), mine.grantedOn())),
                admin.getEmployeeNo())).isInstanceOf(BusinessRuleException.class).hasMessageContaining("付与できる候補がありません");
        assertThat(paid.history(e.getId())).hasSize(1);
    }

    /** 何も選ばなければ断る。候補にない指定（日付違い）は付与されない。 */
    @Test
    void nothingChosenOrNotACandidateIsRefused() {
        employeeService.setHiredOn(e.getId(), LocalDate.of(2026, 6, 1));
        assertThatThrownBy(() -> paid.grantCandidates(List.of(), admin.getEmployeeNo()))
                .isInstanceOf(BusinessRuleException.class).hasMessageContaining("選んでください");
        assertThatThrownBy(() -> paid.grantCandidates(List.of(new CandidateKey(e.getId(), LocalDate.of(2026, 11, 1))),
                admin.getEmployeeNo())).isInstanceOf(BusinessRuleException.class);
        assertThat(paid.history(e.getId())).isEmpty();
    }

    /** 手動の付与：入社日が必要。基準日は入社日から今日まで。日数は0.5日単位で0超40以下。理由が必須。 */
    @Test
    void manualGrantValidation() {
        String admNo = admin.getEmployeeNo();
        LocalDate d = LocalDate.of(2026, 12, 1);
        assertThatThrownBy(() -> paid.grantManually(e.getId(), d, new BigDecimal("5"), "前倒し", admNo))
                .isInstanceOf(BusinessRuleException.class).hasMessageContaining("入社日");
        employeeService.setHiredOn(e.getId(), LocalDate.of(2026, 10, 1));

        assertThatThrownBy(() -> paid.grantManually(e.getId(), LocalDate.of(2026, 9, 30), new BigDecimal("5"), "x", admNo))
                .isInstanceOf(BusinessRuleException.class).hasMessageContaining("入社日より前");
        assertThatThrownBy(() -> paid.grantManually(e.getId(), LocalDate.of(2026, 12, 26), new BigDecimal("5"), "x", admNo))
                .isInstanceOf(BusinessRuleException.class).hasMessageContaining("今日より後");
        assertThatThrownBy(() -> paid.grantManually(e.getId(), d, new BigDecimal("0"), "x", admNo))
                .isInstanceOf(BusinessRuleException.class).hasMessageContaining("0.5日単位");
        assertThatThrownBy(() -> paid.grantManually(e.getId(), d, new BigDecimal("2.3"), "x", admNo))
                .isInstanceOf(BusinessRuleException.class).hasMessageContaining("0.5日単位");
        assertThatThrownBy(() -> paid.grantManually(e.getId(), d, new BigDecimal("40.5"), "x", admNo))
                .isInstanceOf(BusinessRuleException.class).hasMessageContaining("0.5日単位");
        assertThatThrownBy(() -> paid.grantManually(e.getId(), d, new BigDecimal("5"), "  ", admNo))
                .isInstanceOf(BusinessRuleException.class).hasMessageContaining("理由");
        assertThatThrownBy(() -> paid.grantManually(e.getId(), d, new BigDecimal("5"), "あ".repeat(201), admNo))
                .isInstanceOf(BusinessRuleException.class).hasMessageContaining("理由");

        // 端の値は通る（今日の基準日・入社日と同じ日・40日・0.5日）
        paid.grantManually(e.getId(), LocalDate.of(2026, 12, 25), new BigDecimal("40"), "あ".repeat(200), admNo);
        paid.grantManually(e.getId(), LocalDate.of(2026, 10, 1), new BigDecimal("0.5"), "移行", admNo);
        assertThat(paid.history(e.getId())).hasSize(2);
        // 同じ基準日の有効な付与は1つだけ
        assertThatThrownBy(() -> paid.grantManually(e.getId(), LocalDate.of(2026, 10, 1), new BigDecimal("1"), "二重", admNo))
                .isInstanceOf(BusinessRuleException.class).hasMessageContaining("すでにあります");
    }

    /** 入社日の範囲外（1950年より前、1年より先）は断る。空にすれば登録を外せる。 */
    @Test
    void hiredOnRange() {
        assertThatThrownBy(() -> employeeService.setHiredOn(e.getId(), LocalDate.of(1949, 12, 31)))
                .isInstanceOf(BusinessRuleException.class);
        assertThatThrownBy(() -> employeeService.setHiredOn(e.getId(), LocalDate.of(2027, 12, 26)))
                .isInstanceOf(BusinessRuleException.class);
        employeeService.setHiredOn(e.getId(), LocalDate.of(1950, 1, 1));
        employeeService.setHiredOn(e.getId(), LocalDate.of(2027, 12, 25));
        assertThat(paid.statusOf(e.getEmployeeNo()).hiredOn()).isEqualTo(LocalDate.of(2027, 12, 25));
        employeeService.setHiredOn(e.getId(), null);
        assertThat(paid.statusOf(e.getEmployeeNo()).hiredOn()).isNull();
    }

    /** 付与の取消：使われていない付与は取り消せて、残日数から外れる。取り消した基準日は、候補に戻らない。二重の取消は断る。 */
    @Test
    void revokeUnusedGrant() {
        hireAndGrantAll(e, LocalDate.of(2026, 6, 1));
        Long id = paid.history(e.getId()).get(0).getId();
        assertThat(paid.statusOf(e.getEmployeeNo()).remainingToday()).isEqualByComparingTo("10");

        paid.revoke(id, admin.getEmployeeNo());

        Status s = paid.statusOf(e.getEmployeeNo());
        assertThat(s.remainingToday()).isEqualByComparingTo("0");
        assertThat(s.lines()).isEmpty();
        assertThat(paid.history(e.getId())).singleElement().satisfies(g -> {
            assertThat(g.isRevoked()).isTrue();
            assertThat(g.getRevokedBy().getEmployeeNo()).isEqualTo(admin.getEmployeeNo());
        });
        assertThat(candidatesOf(e)).isEmpty();
        assertThatThrownBy(() -> paid.revoke(id, admin.getEmployeeNo())).isInstanceOf(BusinessRuleException.class)
                .hasMessageContaining("すでに取り消されています");
        // 取り消した基準日にも、手動で付け直せる
        paid.grantManually(e.getId(), LocalDate.of(2026, 12, 1), new BigDecimal("10"), "付け直し", admin.getEmployeeNo());
        assertThat(paid.statusOf(e.getEmployeeNo()).remainingToday()).isEqualByComparingTo("10");
    }

    /** 休暇が差し引かれた付与は取り消せない。その休暇を取り下げれば取り消せる。 */
    @Test
    void usedGrantCannotBeRevoked() {
        hireAndGrantAll(e, LocalDate.of(2026, 6, 1));
        Long grant = paid.history(e.getId()).get(0).getId();
        Long leave = leaves.submit(e.getEmployeeNo(), LeaveKind.PAID, LeaveUnit.AM, LocalDate.of(2027, 1, 4), null, "通院");

        assertThatThrownBy(() -> paid.revoke(grant, admin.getEmployeeNo())).isInstanceOf(BusinessRuleException.class)
                .hasMessageContaining("差し引かれた休暇");

        requests.withdraw(leave, e.getEmployeeNo());
        paid.revoke(grant, admin.getEmployeeNo());
        assertThat(paid.history(e.getId()).get(0).isRevoked()).isTrue();
    }

    /** 入社日が登録された社員は、残日数ちょうどまで申請できる。超える1日は「残 0日、申請 1日」で断る。 */
    @Test
    void requestUpToBalanceIsAcceptedAndOneMoreIsRefused() {
        hireAndGrantAll(e, LocalDate.of(2026, 6, 1));

        // 1/4（月）〜1/15（金）は勤務日10日
        Long ten = leaves.submit(e.getEmployeeNo(), LeaveKind.PAID, LeaveUnit.FULL, LocalDate.of(2027, 1, 4),
                LocalDate.of(2027, 1, 15), "旅行");

        assertThat(ten).isNotNull();
        assertThat(paid.statusOf(e.getEmployeeNo()).remainingToday()).isEqualByComparingTo("0");
        assertThatThrownBy(() -> leaves.submit(e.getEmployeeNo(), LeaveKind.PAID, LeaveUnit.FULL,
                LocalDate.of(2027, 1, 18), null, "もう1日")).isInstanceOf(BusinessRuleException.class)
                .hasMessage("年次有給休暇の残日数が足りません（残 0日、申請 1日）。");
        assertThatThrownBy(() -> leaves.submit(e.getEmployeeNo(), LeaveKind.PAID, LeaveUnit.PM,
                LocalDate.of(2027, 1, 18), null, "半日")).isInstanceOf(BusinessRuleException.class)
                .hasMessage("年次有給休暇の残日数が足りません（残 0日、申請 0.5日）。");
    }

    /** 残りが0.5日なら、半日は申請でき、全日は「残 0.5日、申請 1日」で断る。 */
    @Test
    void halfDayBalance() {
        hireAndGrantAll(e, LocalDate.of(2026, 6, 1));
        leaves.submit(e.getEmployeeNo(), LeaveKind.PAID, LeaveUnit.FULL, LocalDate.of(2027, 1, 4),
                LocalDate.of(2027, 1, 13), "9日分");
        assertThat(paid.statusOf(e.getEmployeeNo()).remainingToday()).isEqualByComparingTo("2");

        leaves.submit(e.getEmployeeNo(), LeaveKind.PAID, LeaveUnit.AM, LocalDate.of(2027, 1, 14), null, "午前");
        leaves.submit(e.getEmployeeNo(), LeaveKind.PAID, LeaveUnit.PM, LocalDate.of(2027, 1, 14), null, "午後");
        leaves.submit(e.getEmployeeNo(), LeaveKind.PAID, LeaveUnit.AM, LocalDate.of(2027, 1, 15), null, "午前");
        assertThat(paid.statusOf(e.getEmployeeNo()).remainingToday()).isEqualByComparingTo("0.5");
        assertThatThrownBy(() -> leaves.submit(e.getEmployeeNo(), LeaveKind.PAID, LeaveUnit.FULL,
                LocalDate.of(2027, 1, 18), null, "全日")).isInstanceOf(BusinessRuleException.class)
                .hasMessage("年次有給休暇の残日数が足りません（残 0.5日、申請 1日）。");
        leaves.submit(e.getEmployeeNo(), LeaveKind.PAID, LeaveUnit.AM, LocalDate.of(2027, 1, 18), null, "ちょうど");
        assertThat(paid.statusOf(e.getEmployeeNo()).remainingToday()).isEqualByComparingTo("0");
    }

    /** 申請を取り下げれば、残日数が戻って、また申請できる。 */
    @Test
    void withdrawnLeaveGivesBalanceBack() {
        hireAndGrantAll(e, LocalDate.of(2026, 6, 1));
        Long id = leaves.submit(e.getEmployeeNo(), LeaveKind.PAID, LeaveUnit.FULL, LocalDate.of(2027, 1, 4),
                LocalDate.of(2027, 1, 15), "旅行");
        assertThat(paid.statusOf(e.getEmployeeNo()).remainingToday()).isEqualByComparingTo("0");

        requests.withdraw(id, e.getEmployeeNo());

        assertThat(paid.statusOf(e.getEmployeeNo()).remainingToday()).isEqualByComparingTo("10");
    }

    /** 入社日が登録されていない社員は、付与がなくても申請できる（検査の対象外）。 */
    @Test
    void employeeWithoutHiredOnIsNotChecked() {
        assertThat(leaves.submit(e.getEmployeeNo(), LeaveKind.PAID, LeaveUnit.FULL, LocalDate.of(2027, 1, 4), null, "私用"))
                .isNotNull();
        Status s = paid.statusOf(e.getEmployeeNo());
        assertThat(s.hiredOn()).isNull();
        assertThat(s.fiveDays()).isEmpty();
    }

    /** 年次有給以外の休暇は、残日数の検査をしない（入社日が登録されていて、付与が0日でも申請できる）。 */
    @Test
    void otherKindsAreNotChecked() {
        employeeService.setHiredOn(e.getId(), LocalDate.of(2026, 6, 26));
        for (LeaveKind kind : new LeaveKind[] {LeaveKind.ABSENCE, LeaveKind.COMPENSATORY, LeaveKind.SPECIAL}) {
            LocalDate day = LocalDate.of(2027, 1, 4).plusDays(kind.ordinal());
            assertThat(leaves.submit(e.getEmployeeNo(), kind, LeaveUnit.FULL, day, null, "私用")).isNotNull();
        }
        assertThat(paid.statusOf(e.getEmployeeNo()).uncovered()).isEqualByComparingTo("0");
    }

    /** 基準日より前の日付の休暇は、その付与を使えない。基準日の当日から使える。 */
    @Test
    void leaveBeforeGrantDateIsRefused() {
        hireAndGrantAll(e, LocalDate.of(2026, 6, 1));
        assertThatThrownBy(() -> leaves.submit(e.getEmployeeNo(), LeaveKind.PAID, LeaveUnit.FULL,
                LocalDate.of(2026, 11, 30), null, "付与の前")).isInstanceOf(BusinessRuleException.class)
                .hasMessageContaining("残 0日");
        assertThat(leaves.submit(e.getEmployeeNo(), LeaveKind.PAID, LeaveUnit.FULL, LocalDate.of(2026, 12, 1), null,
                "付与の当日")).isNotNull();
    }

    /** 古い付与（消滅が早い）から差し引かれる。残日数は、有効な付与の残りの合計。 */
    @Test
    void oldestGrantIsUsedFirstAndExpiredGrantIsNotCounted() {
        // 基準日 2025/6/1（10日。消滅 2027/6/1）と 2026/6/1（11日）。今日の時点で、どちらも有効
        hireAndGrantAll(e, LocalDate.of(2024, 12, 1));
        Status before = paid.statusOf(e.getEmployeeNo());
        assertThat(before.lines()).hasSize(2);
        assertThat(before.remainingToday()).isEqualByComparingTo("21");

        leaves.submit(e.getEmployeeNo(), LeaveKind.PAID, LeaveUnit.FULL, LocalDate.of(2027, 1, 4),
                LocalDate.of(2027, 1, 5), "2日");

        Status s = paid.statusOf(e.getEmployeeNo());
        // 新しい順：2026/6/1 が先頭
        assertThat(s.lines().get(0).grant().getGrantedOn()).isEqualTo(LocalDate.of(2026, 6, 1));
        assertThat(s.lines().get(0).used()).isEqualByComparingTo("0");
        assertThat(s.lines().get(1).used()).isEqualByComparingTo("2");
        assertThat(s.lines().get(1).uses()).singleElement().satisfies(u -> {
            assertThat(u.leave().start()).isEqualTo(LocalDate.of(2027, 1, 4));
            assertThat(u.leave().end()).isEqualTo(LocalDate.of(2027, 1, 5));
            assertThat(u.days()).isEqualByComparingTo("2");
            assertThat(u.leave().pending()).isTrue();
        });
        assertThat(s.remainingToday()).isEqualByComparingTo("19");
        assertThat(s.lines().get(1).grant().getDays()).isEqualByComparingTo("10");

        // 時計を進めて、古い付与が時効で消えた後は、残日数に数えない（期限切れの印が付く）
        clock.set(2027, 6, 2, 12, 0);
        Status later = paid.statusOf(e.getEmployeeNo());
        assertThat(later.lines().get(1).valid()).isFalse();
        assertThat(later.lines().get(0).valid()).isTrue();
        assertThat(later.remainingToday()).isEqualByComparingTo("11");
    }

    /** 年5日：承認された年次有給だけを数える。申請中・特別休暇・欠勤・取消済みは数えず、半日は 0.5。 */
    @Test
    void fiveDayCountsApprovedPaidLeaveOnly() {
        hireAndGrantAll(e, LocalDate.of(2026, 6, 1));

        Status start = paid.statusOf(e.getEmployeeNo());
        assertThat(start.fiveDays().get(0).grantedOn()).isEqualTo(LocalDate.of(2026, 12, 1));
        assertThat(start.fiveDays().get(0).deadline()).isEqualTo(LocalDate.of(2027, 11, 30));
        assertThat(start.fiveDays().get(0).taken()).isEqualByComparingTo("0");
        assertThat(start.fiveDays().get(0).shortage()).isEqualByComparingTo("5");
        assertThat(start.fiveDays().get(0).near()).isFalse();

        // 申請中は数えない
        Long pending = leaves.submit(e.getEmployeeNo(), LeaveKind.PAID, LeaveUnit.FULL, LocalDate.of(2027, 1, 4), null, "申請中");
        assertThat(paid.statusOf(e.getEmployeeNo()).fiveDays().get(0).taken()).isEqualByComparingTo("0");
        requests.approve(pending, requests.get(pending, boss.getEmployeeNo()).version(), boss.getEmployeeNo(), null);
        assertThat(paid.statusOf(e.getEmployeeNo()).fiveDays().get(0).taken()).isEqualByComparingTo("1");

        // 半日は 0.5
        approvedLeave(LeaveUnit.AM, LocalDate.of(2027, 1, 5), null);
        assertThat(paid.statusOf(e.getEmployeeNo()).fiveDays().get(0).taken()).isEqualByComparingTo("1.5");

        // 特別休暇・欠勤は数えない
        Long special = leaves.submit(e.getEmployeeNo(), LeaveKind.SPECIAL, LeaveUnit.FULL, LocalDate.of(2027, 1, 6), null, "慶弔");
        requests.approve(special, requests.get(special, boss.getEmployeeNo()).version(), boss.getEmployeeNo(), null);
        Long absence = leaves.submit(e.getEmployeeNo(), LeaveKind.ABSENCE, LeaveUnit.FULL, LocalDate.of(2027, 1, 7), null, "欠勤");
        requests.approve(absence, requests.get(absence, boss.getEmployeeNo()).version(), boss.getEmployeeNo(), null);
        Status s = paid.statusOf(e.getEmployeeNo());
        assertThat(s.fiveDays().get(0).taken()).isEqualByComparingTo("1.5");
        assertThat(s.fiveDays().get(0).shortage()).isEqualByComparingTo("3.5");

        // 5日に達すれば、あとは 0
        approvedLeave(LeaveUnit.FULL, LocalDate.of(2027, 1, 12), LocalDate.of(2027, 1, 14));
        Status done = paid.statusOf(e.getEmployeeNo());
        assertThat(done.fiveDays().get(0).taken()).isEqualByComparingTo("4.5");
        approvedLeave(LeaveUnit.PM, LocalDate.of(2027, 1, 15), null);
        assertThat(paid.statusOf(e.getEmployeeNo()).fiveDays().get(0).shortage()).isEqualByComparingTo("0");
        assertThat(paid.fiveDayShortfalls()).extracting(r -> r.employeeId()).doesNotContain(e.getId());
    }

    /** 年5日の対象は、付与が10日以上のとき。10日未満の付与（比例付与や手動の9.5日）は対象外。 */
    @Test
    void fiveDayAppliesOnlyToGrantsOfTenDaysOrMore() {
        employeeService.setHiredOn(e.getId(), LocalDate.of(2026, 6, 1));
        paid.grantManually(e.getId(), LocalDate.of(2026, 12, 1), new BigDecimal("9.5"), "9.5日", admin.getEmployeeNo());
        assertThat(paid.statusOf(e.getEmployeeNo()).fiveDays()).isEmpty();
        assertThat(paid.fiveDayShortfalls()).extracting(r -> r.employeeId()).doesNotContain(e.getId());

        paid.grantManually(e.getId(), LocalDate.of(2026, 12, 2), new BigDecimal("10"), "10日", admin.getEmployeeNo());
        assertThat(paid.statusOf(e.getEmployeeNo()).fiveDays().get(0).grantedOn()).isEqualTo(LocalDate.of(2026, 12, 2));
    }

    /** 期限が近い（90日以内）未達は印が付き、一覧は期限の近い順に並ぶ。期限を過ぎた1年は対象外（次の付与の1年になる）。 */
    @Test
    void fiveDayNearDeadlineAndShortfallList() {
        Employee later = fx.employee(Role.EMPLOYEE, boss);
        hireAndGrantAll(e, LocalDate.of(2026, 6, 1));
        // 基準日 2026/12/1 → 期限 2027/11/30。90日前は 2027/9/1
        employeeService.setHiredOn(later.getId(), LocalDate.of(2026, 6, 2));
        paid.grantManually(later.getId(), LocalDate.of(2026, 12, 2), new BigDecimal("10"), "試験", admin.getEmployeeNo());

        clock.set(2027, 9, 1, 12, 0);
        assertThat(paid.statusOf(e.getEmployeeNo()).fiveDays().get(0).near()).isTrue();
        clock.set(2027, 8, 31, 12, 0);
        assertThat(paid.statusOf(e.getEmployeeNo()).fiveDays().get(0).near()).isFalse();

        List<PaidLeaveService.FiveDayRow> rows = paid.fiveDayShortfalls().stream()
                .filter(r -> r.employeeId().equals(e.getId()) || r.employeeId().equals(later.getId())).toList();
        assertThat(rows).extracting(PaidLeaveService.FiveDayRow::employeeId).containsExactly(e.getId(), later.getId());

        // 期限（2027/11/30）の当日は、まだ対象。翌日は、その1年が終わっている
        clock.set(2027, 11, 30, 12, 0);
        assertThat(paid.statusOf(e.getEmployeeNo()).fiveDays()).isNotEmpty();
        clock.set(2027, 12, 1, 12, 0);
        assertThat(paid.statusOf(e.getEmployeeNo()).fiveDays()).isEmpty();
    }

    /** 入社日を訂正した、または前倒しで付与したとき、基準日の近くにある有効な付与が候補に添えられる。取消済みの付与は添えない。 */
    @Test
    void candidatesShowNearbyGrants() {
        employeeService.setHiredOn(e.getId(), LocalDate.of(2026, 4, 1));
        paid.grantManually(e.getId(), LocalDate.of(2026, 4, 1), new BigDecimal("10"), "前倒し", admin.getEmployeeNo());
        assertThat(candidatesOf(e)).singleElement().satisfies(c -> {
            assertThat(c.grantedOn()).isEqualTo(LocalDate.of(2026, 10, 1));
            assertThat(c.nearby()).singleElement().satisfies(n -> {
                assertThat(n.grantedOn()).isEqualTo(LocalDate.of(2026, 4, 1));
                assertThat(n.days()).isEqualByComparingTo("10");
            });
        });

        // ちょうど1年離れた付与は近くに数えず、1日でも近ければ数える
        Employee edge = fx.employee(Role.EMPLOYEE, boss);
        employeeService.setHiredOn(edge.getId(), LocalDate.of(2025, 4, 1));
        paid.grantManually(edge.getId(), LocalDate.of(2025, 10, 1), new BigDecimal("10"), "ちょうど1年前", admin.getEmployeeNo());
        assertThat(candidatesOf(edge)).singleElement().satisfies(c -> {
            assertThat(c.grantedOn()).isEqualTo(LocalDate.of(2026, 10, 1));
            assertThat(c.nearby()).isEmpty();
        });
        paid.grantManually(edge.getId(), LocalDate.of(2025, 10, 2), new BigDecimal("1"), "1日だけ近い", admin.getEmployeeNo());
        assertThat(candidatesOf(edge).get(0).nearby()).hasSize(1);

        // 付与済みの基準日を入社日の訂正でずらすと、ずれた基準日が候補に出て、もとの付与が添えられ、変更時に知らせる（true）
        Employee other = fx.employee(Role.EMPLOYEE, boss);
        hireAndGrantAll(other, LocalDate.of(2026, 4, 1));
        assertThat(paid.history(other.getId())).hasSize(1);
        assertThat(employeeService.setHiredOn(other.getId(), LocalDate.of(2026, 4, 2))).isTrue();
        assertThat(candidatesOf(other)).singleElement().satisfies(c -> {
            assertThat(c.grantedOn()).isEqualTo(LocalDate.of(2026, 10, 2));
            assertThat(c.nearby()).extracting(PaidLeaveService.NearbyGrant::grantedOn)
                    .containsExactly(LocalDate.of(2026, 10, 1));
        });
        // 取り消した付与は添えない
        paid.revoke(paid.history(other.getId()).get(0).getId(), admin.getEmployeeNo());
        assertThat(candidatesOf(other).get(0).nearby()).isEmpty();
    }

    /** 入社日を変えても付与の記録がなければ知らせない（false）。変えていなければ false。 */
    @Test
    void hiredOnChangeWarnsOnlyWhenGrantsExist() {
        assertThat(employeeService.setHiredOn(e.getId(), LocalDate.of(2026, 4, 1))).isFalse();
        assertThat(employeeService.setHiredOn(e.getId(), LocalDate.of(2026, 4, 2))).isFalse();
        paid.grantManually(e.getId(), LocalDate.of(2026, 12, 1), new BigDecimal("10"), "試験", admin.getEmployeeNo());
        assertThat(employeeService.setHiredOn(e.getId(), LocalDate.of(2026, 4, 2))).isFalse();
        assertThat(employeeService.setHiredOn(e.getId(), LocalDate.of(2026, 4, 3))).isTrue();
    }

    /** 10日以上の付与が重なっていれば、それぞれの期間の義務が、期限の早い順に出る（早い期限の未達が隠れない）。 */
    @Test
    void overlappingFiveDayObligationsAreAllShown() {
        employeeService.setHiredOn(e.getId(), LocalDate.of(2025, 6, 1));
        paid.grantManually(e.getId(), LocalDate.of(2026, 1, 10), new BigDecimal("10"), "前の付与", admin.getEmployeeNo());
        paid.grantManually(e.getId(), LocalDate.of(2026, 12, 20), new BigDecimal("10"), "後の付与", admin.getEmployeeNo());

        Status s = paid.statusOf(e.getEmployeeNo());
        assertThat(s.fiveDays()).extracting(PaidLeaveService.FiveDay::deadline)
                .containsExactly(LocalDate.of(2027, 1, 9), LocalDate.of(2027, 12, 19));
        assertThat(s.fiveDays().get(0).near()).isTrue();
        assertThat(s.fiveDays().get(1).near()).isFalse();
        // 一覧にも、2行出る（期限の早い順）
        assertThat(paid.fiveDayShortfalls().stream().filter(r -> r.employeeId().equals(e.getId())).toList())
                .extracting(r -> r.fiveDay().deadline())
                .containsExactly(LocalDate.of(2027, 1, 9), LocalDate.of(2027, 12, 19));
    }

    /** 分割した付与（5日＋5日）は、1回で10日以上ではないので、年5日の対象にしない（合計は判定しない）。 */
    @Test
    void splitGrantsAreNotCombined() {
        employeeService.setHiredOn(e.getId(), LocalDate.of(2026, 4, 1));
        paid.grantManually(e.getId(), LocalDate.of(2026, 4, 1), new BigDecimal("5"), "前倒し1", admin.getEmployeeNo());
        paid.grantManually(e.getId(), LocalDate.of(2026, 7, 1), new BigDecimal("5"), "前倒し2", admin.getEmployeeNo());
        assertThat(paid.statusOf(e.getEmployeeNo()).fiveDays()).isEmpty();
    }

    /** 年5日の取得の数え方の端：期間の前日に始まる休暇は数えず、初日・最終日（期限）は数え、期間の翌日は数えない。 */
    @Test
    void fiveDayPeriodEdges() {
        employeeService.setHiredOn(e.getId(), LocalDate.of(2026, 1, 1));
        paid.grantManually(e.getId(), LocalDate.of(2026, 12, 1), new BigDecimal("30"), "試験", admin.getEmployeeNo());
        // 試験の都合で、年次有給の承認済みの行を SQL で入れる（期間の端：2026/11/30、12/1、2027/11/30、12/1）
        for (String day : new String[] {"2026-11-30", "2026-12-01", "2027-11-30", "2027-12-01"}) {
            jdbc.update("insert into requests (type, employee_id, status, reason, leave_kind, leave_unit, leave_start, "
                    + "leave_end, leave_days, created_at) values ('LEAVE', ?, 'APPROVED', 'x', 'PAID', 'FULL', "
                    + "cast(? as date), cast(? as date), 1, now())", e.getId(), day, day);
        }
        clock.set(2027, 3, 1, 12, 0);
        assertThat(paid.statusOf(e.getEmployeeNo()).fiveDays().get(0).taken()).isEqualByComparingTo("2");
        jdbc.update("delete from requests where employee_id = ?", e.getId());
    }

    /** 承認したあとに取り消した休暇は、年5日に数えない。 */
    @Test
    void cancelledLeaveIsNotCounted() {
        hireAndGrantAll(e, LocalDate.of(2026, 6, 1));
        Long leave = approvedLeave(LeaveUnit.FULL, LocalDate.of(2027, 1, 4), LocalDate.of(2027, 1, 5));
        assertThat(paid.statusOf(e.getEmployeeNo()).fiveDays().get(0).taken()).isEqualByComparingTo("2");

        Long cancel = cancels.submit(e.getEmployeeNo(), leave, "予定が変わった");
        requests.approve(cancel, requests.get(cancel, boss.getEmployeeNo()).version(), boss.getEmployeeNo(), null);

        Status s = paid.statusOf(e.getEmployeeNo());
        assertThat(s.fiveDays().get(0).taken()).isEqualByComparingTo("0");
        assertThat(s.remainingToday()).isEqualByComparingTo("10");
    }

    /** すでに付与を超えて取っている社員（入社日の登録前に取った分）でも、残りの範囲なら申請できる。超える分は断る。 */
    @Test
    void alreadyOverdrawnEmployeeCanStillRequestWithinBalance() {
        // 入社日の登録前に、付与の前の日付で1日取っていた（超過 1日）
        leaves.submit(e.getEmployeeNo(), LeaveKind.PAID, LeaveUnit.FULL, LocalDate.of(2026, 11, 30), null, "登録前");
        hireAndGrantAll(e, LocalDate.of(2026, 6, 1));
        Status s = paid.statusOf(e.getEmployeeNo());
        assertThat(s.uncovered()).isEqualByComparingTo("1");
        assertThat(s.remainingToday()).isEqualByComparingTo("10");

        leaves.submit(e.getEmployeeNo(), LeaveKind.PAID, LeaveUnit.FULL, LocalDate.of(2027, 1, 4),
                LocalDate.of(2027, 1, 14), "9日");
        assertThatThrownBy(() -> leaves.submit(e.getEmployeeNo(), LeaveKind.PAID, LeaveUnit.FULL,
                LocalDate.of(2027, 1, 15), LocalDate.of(2027, 1, 18), "2日")).isInstanceOf(BusinessRuleException.class)
                .hasMessage("年次有給休暇の残日数が足りません（残 1日、申請 2日）。");
    }

    /** 先の日付の休暇が残りを使い切っていても、前の日付の申請は、前の日付の付与で足りるなら通り、足りなければ断る。 */
    @Test
    void earlierRequestAfterLaterOneUsesBalance() {
        employeeService.setHiredOn(e.getId(), LocalDate.of(2026, 6, 1));
        paid.grantManually(e.getId(), LocalDate.of(2026, 12, 1), new BigDecimal("2"), "A", admin.getEmployeeNo());
        leaves.submit(e.getEmployeeNo(), LeaveKind.PAID, LeaveUnit.FULL, LocalDate.of(2027, 1, 18),
                LocalDate.of(2027, 1, 19), "先の日付で使い切る");
        assertThatThrownBy(() -> leaves.submit(e.getEmployeeNo(), LeaveKind.PAID, LeaveUnit.FULL,
                LocalDate.of(2027, 1, 4), null, "前の日付")).isInstanceOf(BusinessRuleException.class)
                .hasMessage("年次有給休暇の残日数が足りません（残 0日、申請 1日）。");
    }

    /** 同時の申請：残 1日に、別の日の全日の申請を同時に4件出しても、通るのは1件だけ。 */
    @Test
    void concurrentRequestsCannotOverspend() throws Exception {
        employeeService.setHiredOn(e.getId(), LocalDate.of(2026, 6, 1));
        paid.grantManually(e.getId(), LocalDate.of(2026, 12, 1), new BigDecimal("1"), "試験", admin.getEmployeeNo());
        int n = 4;
        java.util.concurrent.ExecutorService pool = java.util.concurrent.Executors.newFixedThreadPool(n);
        java.util.concurrent.CyclicBarrier barrier = new java.util.concurrent.CyclicBarrier(n);
        List<java.util.concurrent.Future<Boolean>> results = new java.util.ArrayList<>();
        for (int i = 0; i < n; i++) {
            LocalDate day = LocalDate.of(2027, 1, 4).plusDays(i);
            results.add(pool.submit(() -> {
                barrier.await();
                try {
                    leaves.submit(e.getEmployeeNo(), LeaveKind.PAID, LeaveUnit.FULL, day, null, "同時");
                    return true;
                } catch (BusinessRuleException ex) {
                    return false;
                }
            }));
        }
        int ok = 0;
        for (java.util.concurrent.Future<Boolean> f : results) {
            if (f.get()) {
                ok++;
            }
        }
        pool.shutdown();
        assertThat(ok).isEqualTo(1);
        assertThat(paid.statusOf(e.getEmployeeNo()).uncovered()).isEqualByComparingTo("0");
    }

    /** 同じ候補を同時に2回付与しても、付与は1件だけ（もう一方は断られる）。 */
    @Test
    void concurrentGrantsDoNotDuplicate() throws Exception {
        employeeService.setHiredOn(e.getId(), LocalDate.of(2026, 6, 1));
        CandidateKey key = new CandidateKey(e.getId(), LocalDate.of(2026, 12, 1));
        java.util.concurrent.ExecutorService pool = java.util.concurrent.Executors.newFixedThreadPool(2);
        java.util.concurrent.CyclicBarrier barrier = new java.util.concurrent.CyclicBarrier(2);
        List<java.util.concurrent.Future<Boolean>> results = new java.util.ArrayList<>();
        for (int i = 0; i < 2; i++) {
            results.add(pool.submit(() -> {
                barrier.await();
                try {
                    paid.grantCandidates(List.of(key), admin.getEmployeeNo());
                    return true;
                } catch (BusinessRuleException ex) {
                    return false;
                }
            }));
        }
        int ok = 0;
        for (java.util.concurrent.Future<Boolean> f : results) {
            if (f.get()) {
                ok++;
            }
        }
        pool.shutdown();
        assertThat(ok).isEqualTo(1);
        assertThat(paid.history(e.getId())).hasSize(1);
        assertThat(paid.statusOf(e.getEmployeeNo()).remainingToday()).isEqualByComparingTo("10");
    }

    /** 付与の取消と同時の申請：どちらの順になっても、付与を取り消したうえで休暇が差し引かれた状態にはならない。 */
    @Test
    void revokeAndRequestDoNotBothSucceed() throws Exception {
        hireAndGrantAll(e, LocalDate.of(2026, 6, 1));
        Long grant = paid.history(e.getId()).get(0).getId();
        java.util.concurrent.ExecutorService pool = java.util.concurrent.Executors.newFixedThreadPool(2);
        java.util.concurrent.CyclicBarrier barrier = new java.util.concurrent.CyclicBarrier(2);
        java.util.concurrent.Future<Boolean> revoke = pool.submit(() -> {
            barrier.await();
            try {
                paid.revoke(grant, admin.getEmployeeNo());
                return true;
            } catch (BusinessRuleException ex) {
                return false;
            }
        });
        java.util.concurrent.Future<Boolean> submit = pool.submit(() -> {
            barrier.await();
            try {
                leaves.submit(e.getEmployeeNo(), LeaveKind.PAID, LeaveUnit.FULL, LocalDate.of(2027, 1, 4), null, "同時");
                return true;
            } catch (BusinessRuleException ex) {
                return false;
            }
        });
        boolean revoked = revoke.get();
        boolean submitted = submit.get();
        pool.shutdown();
        assertThat(revoked && submitted).as("取消と申請が両方成功してはいけない").isFalse();
        assertThat(paid.statusOf(e.getEmployeeNo()).uncovered()).isEqualByComparingTo("0");
    }
}
