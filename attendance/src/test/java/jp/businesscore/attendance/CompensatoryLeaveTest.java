package jp.businesscore.attendance;

import static org.assertj.core.api.Assertions.assertThat;
import static org.assertj.core.api.Assertions.assertThatThrownBy;
import static org.hamcrest.Matchers.containsString;
import static org.hamcrest.Matchers.not;
import static org.springframework.security.test.web.servlet.request.SecurityMockMvcRequestPostProcessors.csrf;
import static org.springframework.security.test.web.servlet.request.SecurityMockMvcRequestPostProcessors.user;
import static org.springframework.test.web.servlet.request.MockMvcRequestBuilders.get;
import static org.springframework.test.web.servlet.request.MockMvcRequestBuilders.post;
import static org.springframework.test.web.servlet.result.MockMvcResultMatchers.content;
import static org.springframework.test.web.servlet.result.MockMvcResultMatchers.flash;
import static org.springframework.test.web.servlet.result.MockMvcResultMatchers.status;

import java.time.LocalDate;
import java.time.LocalTime;
import java.util.List;
import java.util.concurrent.Callable;
import java.util.concurrent.CountDownLatch;
import java.util.concurrent.ExecutorService;
import java.util.concurrent.Executors;
import java.util.concurrent.Future;
import jakarta.persistence.EntityManagerFactory;
import org.hibernate.SessionFactory;
import org.hibernate.stat.Statistics;
import jp.businesscore.attendance.common.BusinessRuleException;
import jp.businesscore.attendance.employee.Employee;
import jp.businesscore.attendance.employee.EmployeeService;
import jp.businesscore.attendance.employee.Role;
import jp.businesscore.attendance.labor.LaborAgreementService;
import jp.businesscore.attendance.punch.PunchService;
import jp.businesscore.attendance.request.CancelService;
import jp.businesscore.attendance.request.LeaveKind;
import jp.businesscore.attendance.request.LeaveService;
import jp.businesscore.attendance.request.LeaveUnit;
import jp.businesscore.attendance.request.OvertimeKind;
import jp.businesscore.attendance.request.OvertimeService;
import jp.businesscore.attendance.request.RequestService;
import jp.businesscore.attendance.workpattern.WorkPatternRepository;
import org.junit.jupiter.api.AfterEach;
import org.junit.jupiter.api.BeforeEach;
import org.junit.jupiter.api.Test;
import org.springframework.beans.factory.annotation.Autowired;
import org.springframework.boot.test.autoconfigure.web.servlet.AutoConfigureMockMvc;
import org.springframework.boot.test.context.SpringBootTest;
import org.springframework.context.annotation.Import;
import org.springframework.jdbc.core.JdbcTemplate;
import org.springframework.test.web.servlet.MockMvc;
import org.springframework.test.web.servlet.request.RequestPostProcessor;

/**
 * 代休と休日労働のひもづけ（J4b-3）：提出の検査（ひもづけ先・日付・期限・日数の合計）、休日労働の取消との関係、
 * 画面の表示、期限の設定を確かめる。共有の DB に残る日付とぶつからないよう、2075年以降の日付を使う。
 */
@SpringBootTest
@AutoConfigureMockMvc
@Import({PostgresTestConfig.class, MutableClock.Config.class, TestRoutes.Config.class})
class CompensatoryLeaveTest {

    /** 休日労働の日（土曜日）。 */
    private static final LocalDate SAT = LocalDate.of(2075, 1, 5);

    /** 休日労働の翌々日（月曜日。勤務日）。 */
    private static final LocalDate MON = LocalDate.of(2075, 1, 7);

    /** 画面の呼び出しに使う MockMvc。 */
    @Autowired
    private MockMvc mvc;

    /** 休暇のサービス。 */
    @Autowired
    private LeaveService leaves;

    /** 時間外・休日労働のサービス。 */
    @Autowired
    private OvertimeService overtimes;

    /** 取消のサービス。 */
    @Autowired
    private CancelService cancels;

    /** 申請のサービス。 */
    @Autowired
    private RequestService requests;

    /** 社員のサービス。 */
    @Autowired
    private EmployeeService employeeService;

    /** 打刻のサービス。 */
    @Autowired
    private PunchService punch;

    /** 設定のサービス。 */
    @Autowired
    private LaborAgreementService labor;

    /** 勤務区分のリポジトリ。 */
    @Autowired
    private WorkPatternRepository patterns;

    /** 動かせる時計。 */
    @Autowired
    private MutableClock clock;

    /** JDBC（ひもづけのない古い代休を作る）。 */
    @Autowired
    private JdbcTemplate jdbc;

    /** Hibernate の統計を取るためのファクトリ。 */
    @Autowired
    private EntityManagerFactory emf;

    /** 補助。 */
    private RequestFixtures fx;

    /** 管理者。 */
    private Employee admin;

    /** 上長。 */
    private Employee boss;

    /** 申請者。 */
    private Employee e;

    /** 承認済みの休日労働（土曜日）。 */
    private Long work;

    /** 試験ごとに、時計を決め、社員と承認済みの休日労働を作る。 */
    @BeforeEach
    void setUp() {
        fx = new RequestFixtures(employeeService, patterns, punch, clock);
        clock.set(2075, 1, 2, 12, 0);
        admin = fx.employee(Role.ADMIN, null);
        boss = fx.employee(Role.APPROVER, null);
        e = fx.employee(Role.EMPLOYEE, boss);
        work = approvedHolidayWork(e, SAT);
    }

    /** 時計と設定を戻す。 */
    @AfterEach
    void cleanUp() {
        clock.set(2026, 12, 25, 12, 0);
        labor.update(false, 1, LocalTime.of(5, 0), 3, labor.current().getVersion(), admin.getEmployeeNo());
    }

    /**
     * 休日労働を申請して、上長が承認する。
     *
     * @param who  申請者
     * @param date 日付（休日）
     * @return 申請の主キー
     */
    private Long approvedHolidayWork(Employee who, LocalDate date) {
        Long id = overtimes.submit(who.getEmployeeNo(), OvertimeKind.HOLIDAY, date, LocalTime.of(10, 0),
                LocalTime.of(13, 0), "障害対応");
        approve(id);
        return id;
    }

    /**
     * 上長が承認する。
     *
     * @param id 申請の主キー
     */
    private void approve(Long id) {
        requests.approve(id, requests.get(id, boss.getEmployeeNo()).version(), boss.getEmployeeNo(), null);
    }

    /**
     * 代休を申請する。
     *
     * @param who  申請者
     * @param unit 単位
     * @param from 開始日
     * @param to   終了日（なければ null）
     * @param link ひもづける休日労働
     * @return 申請の主キー
     */
    private Long compensatory(Employee who, LeaveUnit unit, LocalDate from, LocalDate to, Long link) {
        return leaves.submit(who.getEmployeeNo(), LeaveKind.COMPENSATORY, unit, from, to, "代休", link);
    }

    /**
     * 代休を取り消す（取消を申請して承認する）。
     *
     * @param id 代休の申請の主キー
     */
    private void cancelLeave(Long id) {
        approve(id);
        approve(cancels.submit(e.getEmployeeNo(), id, "やめる"));
    }

    /**
     * 画面を、社員として呼ぶための後処理。
     *
     * @param who 社員
     * @return 後処理
     */
    private RequestPostProcessor as(Employee who) {
        return user(who.getEmployeeNo()).roles(who.getRole().name());
    }

    /** ひもづけは、代休では必須。代休以外では指定できない。 */
    @Test
    void linkIsRequiredOnlyForCompensatory() {
        assertThatThrownBy(() -> compensatory(e, LeaveUnit.FULL, MON, null, null))
                .isInstanceOf(BusinessRuleException.class).hasMessageContaining("どの休日労働の代わりか");
        assertThatThrownBy(() -> leaves.submit(e.getEmployeeNo(), LeaveKind.PAID, LeaveUnit.FULL, MON, null, "私用", work))
                .isInstanceOf(BusinessRuleException.class).hasMessageContaining("代休だけ");
        assertThat(leaves.submit(e.getEmployeeNo(), LeaveKind.SPECIAL, LeaveUnit.FULL, MON, null, "慶弔", null))
                .isNotNull();
    }

    /** 承認済みの休日労働の後の勤務日に、全日の代休が出せる。詳細に、代わりの休日労働が出る。 */
    @Test
    void fullDayLinksToHolidayWork() throws Exception {
        Long id = compensatory(e, LeaveUnit.FULL, MON, null, work);
        mvc.perform(get("/requests/" + id).with(as(e))).andExpect(status().isOk())
                .andExpect(content().string(containsString("代わりの休日労働：休日労働 2075/1/5 10:00〜13:00")))
                .andExpect(content().string(containsString("割増賃金はなくなりません")));
        mvc.perform(get("/requests/" + work).with(as(e))).andExpect(status().isOk())
                .andExpect(content().string(containsString("代休 2075/1/7（1日）・申請中")))
                .andExpect(content().string(containsString("これ以上は取れません")));
    }

    /** ひもづけ先は、本人の、承認済みで取り消されていない休日労働だけ。 */
    @Test
    void linkTargetMustBeValid() {
        Employee other = fx.employee(Role.EMPLOYEE, boss);
        assertThatThrownBy(() -> compensatory(other, LeaveUnit.FULL, MON, null, work))
                .isInstanceOf(BusinessRuleException.class).hasMessageContaining("見つかりません");
        assertThatThrownBy(() -> compensatory(e, LeaveUnit.FULL, MON, null, 999999999L))
                .isInstanceOf(BusinessRuleException.class).hasMessageContaining("見つかりません");
        // 時間外（休日労働でない）
        Long overtime = overtimes.submit(e.getEmployeeNo(), OvertimeKind.OVERTIME, LocalDate.of(2075, 1, 3),
                LocalTime.of(19, 0), LocalTime.of(21, 0), "繁忙");
        approve(overtime);
        assertThatThrownBy(() -> compensatory(e, LeaveUnit.FULL, MON, null, overtime))
                .isInstanceOf(BusinessRuleException.class).hasMessageContaining("見つかりません");
        // 代休そのものは指せない
        Long leave = compensatory(e, LeaveUnit.AM, MON, null, work);
        assertThatThrownBy(() -> compensatory(e, LeaveUnit.PM, MON, null, leave))
                .isInstanceOf(BusinessRuleException.class).hasMessageContaining("見つかりません");
        // 申請中の休日労働
        Long pending = overtimes.submit(e.getEmployeeNo(), OvertimeKind.HOLIDAY, SAT.plusDays(7), LocalTime.of(10, 0),
                LocalTime.of(12, 0), "障害対応");
        assertThatThrownBy(() -> compensatory(e, LeaveUnit.FULL, MON.plusDays(7), null, pending))
                .isInstanceOf(BusinessRuleException.class).hasMessageContaining("承認済み");
    }

    /** 取り消された休日労働・申請中の取消がある休日労働には、ひもづけられない。 */
    @Test
    void cancelledOrCancellingWorkIsRefused() {
        Long second = approvedHolidayWork(e, SAT.plusDays(7));
        Long cancel = cancels.submit(e.getEmployeeNo(), second, "なくなった");
        assertThatThrownBy(() -> compensatory(e, LeaveUnit.FULL, MON.plusDays(7), null, second))
                .isInstanceOf(BusinessRuleException.class).hasMessageContaining("申請中の取消");
        approve(cancel);
        assertThatThrownBy(() -> compensatory(e, LeaveUnit.FULL, MON.plusDays(7), null, second))
                .isInstanceOf(BusinessRuleException.class).hasMessageContaining("承認済みで、取り消されていない");
    }

    /** 代休は、休日労働の日より後。 */
    @Test
    void mustBeAfterTheHolidayWork() {
        assertThatThrownBy(() -> compensatory(e, LeaveUnit.FULL, LocalDate.of(2075, 1, 4), null, work))
                .isInstanceOf(BusinessRuleException.class).hasMessageContaining("より後の日");
    }

    /** 期限（初期値3か月）：最後の日が休日労働の日の3か月後ちょうどなら通り、その後なら断る。0 は期限なし。 */
    @Test
    void deadlineFollowsTheSetting() {
        LocalDate limit = LocalDate.of(2075, 4, 5);
        assertThat(labor.current().getCompensatoryDeadlineMonths()).isEqualTo(3);
        assertThatThrownBy(() -> compensatory(e, LeaveUnit.FULL, LocalDate.of(2075, 4, 8), null, work))
                .isInstanceOf(BusinessRuleException.class).hasMessageContaining("期限を過ぎています")
                .hasMessageContaining("2075/4/5まで");
        assertThat(compensatory(e, LeaveUnit.FULL, limit, null, work)).isNotNull();
        Long other = approvedHolidayWork(e, SAT.plusDays(7));
        labor.update(false, 1, LocalTime.of(5, 0), 0, labor.current().getVersion(), admin.getEmployeeNo());
        clock.set(2075, 1, 2, 12, 0);
        assertThat(compensatory(e, LeaveUnit.FULL, LocalDate.of(2075, 12, 31), null, other)).isNotNull();
    }

    /** 1件の休日労働に取れる代休は、合計1日分まで（午前休＋午後休はよい。取り消した分は数えない）。 */
    @Test
    void totalIsLimitedToOneDay() {
        Long am = compensatory(e, LeaveUnit.AM, MON, null, work);
        assertThatThrownBy(() -> compensatory(e, LeaveUnit.FULL, MON.plusDays(1), null, work))
                .isInstanceOf(BusinessRuleException.class).hasMessageContaining("あと0.5日分");
        Long pm = compensatory(e, LeaveUnit.PM, MON.plusDays(1), null, work);
        assertThatThrownBy(() -> compensatory(e, LeaveUnit.AM, MON.plusDays(2), null, work))
                .isInstanceOf(BusinessRuleException.class).hasMessageContaining("あと0日分");
        // 取り消した分は数えない
        cancelLeave(pm);
        assertThat(compensatory(e, LeaveUnit.PM, MON.plusDays(2), null, work)).isNotNull();
        assertThat(am).isNotNull();
    }

    /** 勤務日が2日以上の全日の代休は、1日を超えるので断る。 */
    @Test
    void multiDayFullIsRefused() {
        assertThatThrownBy(() -> compensatory(e, LeaveUnit.FULL, MON, MON.plusDays(1), work))
                .isInstanceOf(BusinessRuleException.class).hasMessageContaining("あと1日分");
    }

    /** 日をまたぐ休日労働（日曜22:00〜月曜10:00）の代休は、触れる最後の日（月曜）より後から。終了がちょうど 0:00 なら、その前の日の翌日から。 */
    @Test
    void overnightWorkUsesItsLastDay() {
        LocalDate sun = LocalDate.of(2075, 1, 6);
        Long overnight = approvedOvernight(sun, LocalTime.of(22, 0), LocalTime.of(10, 0));
        assertThatThrownBy(() -> compensatory(e, LeaveUnit.AM, MON, null, overnight))
                .isInstanceOf(BusinessRuleException.class).hasMessageContaining("最後の日（2075/1/7）より後");
        assertThat(compensatory(e, LeaveUnit.FULL, MON.plusDays(1), null, overnight)).isNotNull();
        Long untilMidnight = approvedOvernight(sun.plusDays(7), LocalTime.of(22, 0), LocalTime.MIDNIGHT);
        assertThat(compensatory(e, LeaveUnit.FULL, MON.plusDays(7), null, untilMidnight)).isNotNull();
    }

    /**
     * 日をまたぐ休日労働を申請して、上長が承認する。
     *
     * @param date  開始の日（休日）
     * @param start 開始の時刻
     * @param end   終了の時刻（開始以前なら翌日）
     * @return 申請の主キー
     */
    private Long approvedOvernight(LocalDate date, LocalTime start, LocalTime end) {
        Long id = overtimes.submit(e.getEmployeeNo(), OvertimeKind.HOLIDAY, date, start, end, "障害対応");
        approve(id);
        return id;
    }

    /** 期間が休日労働の日から始まる全日（土〜月）は、日数が1日でも「より後」の検査で断る。 */
    @Test
    void periodStartingOnTheWorkDayIsRefused() {
        assertThatThrownBy(() -> compensatory(e, LeaveUnit.FULL, SAT, MON, work))
                .isInstanceOf(BusinessRuleException.class).hasMessageContaining("より後の日");
    }

    /** 差し戻された代休は、数えない。 */
    @Test
    void rejectedLeaveIsNotCounted() {
        Long leave = compensatory(e, LeaveUnit.FULL, MON, null, work);
        requests.reject(leave, requests.get(leave, boss.getEmployeeNo()).version(), boss.getEmployeeNo(), "別の日に");
        assertThat(compensatory(e, LeaveUnit.FULL, MON.plusDays(1), null, work)).isNotNull();
    }

    /** 月末の期限：11/30 の3か月後は 2/28（月末にそろえる）。 */
    @Test
    void deadlineClampsToMonthEnd() {
        clock.set(2080, 11, 25, 12, 0);
        Long w = approvedHolidayWork(e, LocalDate.of(2080, 11, 30));
        assertThatThrownBy(() -> compensatory(e, LeaveUnit.FULL, LocalDate.of(2081, 3, 3), null, w))
                .isInstanceOf(BusinessRuleException.class).hasMessageContaining("2081/2/28まで");
        assertThat(compensatory(e, LeaveUnit.FULL, LocalDate.of(2081, 2, 28), null, w)).isNotNull();
    }

    /** 取消の確定の直前に、有効な代休が見つかれば、取り消さずに断る（取消の提出のあとに代休がひもづいた場合）。 */
    @Test
    void approvingWorkCancelRechecksLinks() {
        Long leave = compensatory(e, LeaveUnit.FULL, MON, null, work);
        jdbc.update("update requests set compensates_request_id = null where id = ?", leave);
        Long cancel = cancels.submit(e.getEmployeeNo(), work, "やめる");
        jdbc.update("update requests set compensates_request_id = ? where id = ?", work, leave);
        assertThatThrownBy(() -> approve(cancel)).isInstanceOf(BusinessRuleException.class)
                .hasMessageContaining("有効な代休がひもづいています");
        assertThat(requests.get(work, e.getEmployeeNo()).cancelled()).isFalse();
    }

    /** 代休の提出と、その休日労働の取消の提出を同時に出すと、片方だけが通る（休日労働の行のロックで守る）。 */
    @Test
    void leaveAndWorkCancelCannotBothSucceed() throws Exception {
        ExecutorService pool = Executors.newFixedThreadPool(2);
        try {
            CountDownLatch go = new CountDownLatch(1);
            Callable<Boolean> leave = () -> {
                go.await();
                try {
                    compensatory(e, LeaveUnit.FULL, MON, null, work);
                    return true;
                } catch (BusinessRuleException ex) {
                    return false;
                }
            };
            Callable<Boolean> cancel = () -> {
                go.await();
                try {
                    cancels.submit(e.getEmployeeNo(), work, "やめる");
                    return true;
                } catch (BusinessRuleException ex) {
                    return false;
                }
            };
            Future<Boolean> a = pool.submit(leave);
            Future<Boolean> b = pool.submit(cancel);
            go.countDown();
            assertThat((a.get() ? 1 : 0) + (b.get() ? 1 : 0)).isEqualTo(1);
        } finally {
            pool.shutdownNow();
        }
    }

    /** 説明：休日労働を承認した人には、代休の一覧ではなく日数だけが出る。管理者・本人には一覧が出る。 */
    @Test
    void approverSeesOnlyTheTotal() throws Exception {
        compensatory(e, LeaveUnit.AM, MON, null, work);
        mvc.perform(get("/requests/" + work).with(as(boss))).andExpect(status().isOk())
                .andExpect(content().string(containsString("代休：0.5日分が申請されています")))
                .andExpect(content().string(not(containsString("代休 2075/1/7"))));
        mvc.perform(get("/requests/" + work).with(as(admin))).andExpect(status().isOk())
                .andExpect(content().string(containsString("代休 2075/1/7 午前休（0.5日）・申請中")));
    }

    /** 説明：期限を過ぎた休日労働、取消の申請中の休日労働、取り消された休日労働。 */
    @Test
    void notesShowExpiredAndCancelling() throws Exception {
        clock.set(2075, 4, 10, 12, 0);
        mvc.perform(get("/requests/" + work).with(as(e))).andExpect(status().isOk())
                .andExpect(content().string(containsString("期限 2075/4/5を過ぎています")));
        clock.set(2075, 1, 2, 12, 0);
        Long cancel = cancels.submit(e.getEmployeeNo(), work, "やめる");
        mvc.perform(get("/requests/" + work).with(as(e))).andExpect(content().string(
                containsString("取消の申請中のため、代休はひもづけられません")));
        approve(cancel);
        mvc.perform(get("/requests/" + work).with(as(e))).andExpect(status().isOk())
                .andExpect(content().string(not(containsString("代休のひもづけ"))));
    }

    /** 休日労働の取消は、有効な代休（申請中を含む）があれば断る。代休を取り下げれば、取り消せる。 */
    @Test
    void workCannotBeCancelledWhileLinked() {
        Long leave = compensatory(e, LeaveUnit.FULL, MON, null, work);
        assertThatThrownBy(() -> cancels.submit(e.getEmployeeNo(), work, "やめる"))
                .isInstanceOf(BusinessRuleException.class).hasMessageContaining("有効な代休");
        requests.withdraw(leave, e.getEmployeeNo());
        assertThat(cancels.submit(e.getEmployeeNo(), work, "やめる")).isNotNull();
    }

    /** 画面：休日労働の側に、残りの日数と期限が出る。ひもづけのない古い代休は、その旨が出る。 */
    @Test
    void notesShowRemainingAndLegacy() throws Exception {
        compensatory(e, LeaveUnit.AM, MON, null, work);
        mvc.perform(get("/requests/" + work).with(as(e))).andExpect(status().isOk())
                .andExpect(content().string(containsString("あと0.5日分・期限 2075/4/5")));
        Long legacy = compensatory(e, LeaveUnit.PM, MON, null, work);
        jdbc.update("update requests set compensates_request_id = null where id = ?", legacy);
        mvc.perform(get("/requests/" + legacy).with(as(e))).andExpect(status().isOk())
                .andExpect(content().string(containsString("ひもづけなし")));
        labor.update(false, 1, LocalTime.of(5, 0), 0, labor.current().getVersion(), admin.getEmployeeNo());
        clock.set(2075, 1, 2, 12, 0);
        mvc.perform(get("/requests/" + work).with(as(e))).andExpect(content().string(containsString("期限なし")));
    }

    /** 画面：申請の画面に候補が出て、代休で申請できる。ほかの種類では、選択の残りは無視される。 */
    @Test
    void formListsCandidatesAndSubmits() throws Exception {
        mvc.perform(get("/requests/leave").with(as(e))).andExpect(status().isOk())
                .andExpect(content().string(containsString("休日労働 2075/1/5 10:00〜13:00")))
                .andExpect(content().string(containsString("あと1日分・期限 2075/4/5")));
        mvc.perform(post("/requests/leave").with(as(e)).with(csrf()).param("kind", "COMPENSATORY")
                .param("unit", "FULL").param("start", MON.toString()).param("reason", "代休"))
                .andExpect(status().isOk()).andExpect(content().string(containsString("どの休日労働の代わりか")));
        mvc.perform(post("/requests/leave").with(as(e)).with(csrf()).param("kind", "SPECIAL").param("unit", "FULL")
                .param("start", MON.plusDays(1).toString()).param("reason", "慶弔").param("compensates", work.toString()))
                .andExpect(status().is3xxRedirection());
        mvc.perform(post("/requests/leave").with(as(e)).with(csrf()).param("kind", "COMPENSATORY")
                .param("unit", "FULL").param("start", MON.toString()).param("reason", "代休")
                .param("compensates", work.toString())).andExpect(status().is3xxRedirection());
        // 使い切った休日労働は、候補から消える
        mvc.perform(get("/requests/leave").with(as(e))).andExpect(status().isOk())
                .andExpect(content().string(not(containsString("休日労働 2075/1/5 10:00〜13:00"))))
                .andExpect(content().string(containsString("ひもづけられる休日労働")));
    }

    /** 候補は、使い切った・申請中の取消がある・他人の休日労働を含めない。 */
    @Test
    void candidatesExcludeUnusable() {
        assertThat(leaves.candidates(e.getEmployeeNo())).extracting(LeaveService.Candidate::id).containsExactly(work);
        Long second = approvedHolidayWork(e, SAT.plusDays(7));
        cancels.submit(e.getEmployeeNo(), second, "やめる");
        compensatory(e, LeaveUnit.AM, MON, null, work);
        List<LeaveService.Candidate> list = leaves.candidates(e.getEmployeeNo());
        assertThat(list).extracting(LeaveService.Candidate::id).containsExactly(work);
        assertThat(list.get(0).remainingDays()).isEqualByComparingTo("0.5");
        assertThat(list.get(0).deadline()).isEqualTo(LocalDate.of(2075, 4, 5));
        assertThat(leaves.candidates(boss.getEmployeeNo())).isEmpty();
    }

    /** 同じ休日労働に、全日の代休を同時に出すと、片方だけが通る（休日労働の行のロックで守る）。 */
    @Test
    void concurrentSubmissionsCannotExceedOneDay() throws Exception {
        ExecutorService pool = Executors.newFixedThreadPool(2);
        try {
            CountDownLatch go = new CountDownLatch(1);
            List<Future<Boolean>> results = new java.util.ArrayList<>();
            for (int i = 0; i < 2; i++) {
                LocalDate day = MON.plusDays(i);
                Callable<Boolean> task = () -> {
                    go.await();
                    try {
                        compensatory(e, LeaveUnit.FULL, day, null, work);
                        return true;
                    } catch (BusinessRuleException ex) {
                        return false;
                    }
                };
                results.add(pool.submit(task));
            }
            go.countDown();
            long ok = 0;
            for (Future<Boolean> f : results) {
                ok += f.get() ? 1 : 0;
            }
            assertThat(ok).isEqualTo(1);
            assertThat(leaves.candidates(e.getEmployeeNo())).isEmpty();
        } finally {
            pool.shutdownNow();
        }
    }

    /** ひもづいた休日労働・代休が増えても、自分の申請の一覧の問い合わせの回数が増えない。 */
    @Test
    void listQueriesDoNotGrowWithLinks() {
        Employee few = fx.employee(Role.EMPLOYEE, boss);
        Employee many = fx.employee(Role.EMPLOYEE, boss);
        linkMany(few, 1);
        linkMany(many, 4);
        Statistics stats = emf.unwrap(SessionFactory.class).getStatistics();
        stats.clear();
        assertThat(requests.findMine(few.getEmployeeNo())).hasSize(2);
        long fewCount = stats.getPrepareStatementCount();
        stats.clear();
        assertThat(requests.findMine(many.getEmployeeNo())).hasSize(8);
        assertThat(stats.getPrepareStatementCount()).as("休日労働と代休の一覧").isEqualTo(fewCount);
    }

    /**
     * 休日労働とそのひもづけの代休を、指定の組数だけ出す。
     *
     * @param who   申請者
     * @param pairs 組数
     */
    private void linkMany(Employee who, int pairs) {
        for (int i = 0; i < pairs; i++) {
            Long w = approvedHolidayWork(who, SAT.plusWeeks(i + 2L));
            compensatory(who, LeaveUnit.FULL, MON.plusWeeks(i + 3L), null, w);
        }
    }

    /** 取り消された休日労働は候補に出ず、取り消された代休は休日労働の説明に出ない。 */
    @Test
    void cancelledItemsAreHidden() throws Exception {
        Long second = approvedHolidayWork(e, SAT.plusDays(7));
        approve(cancels.submit(e.getEmployeeNo(), second, "なくなった"));
        assertThat(leaves.candidates(e.getEmployeeNo())).extracting(LeaveService.Candidate::id).containsExactly(work);
        Long leave = compensatory(e, LeaveUnit.FULL, MON, null, work);
        cancelLeave(leave);
        mvc.perform(get("/requests/" + work).with(as(e))).andExpect(status().isOk())
                .andExpect(content().string(containsString("代休は、まだ申請されていません")));
    }

    /** 設定：期限は0〜12か月。5つの引数の更新では、期限は変わらない。 */
    @Test
    void deadlineSettingIsValidated() {
        long v = labor.current().getVersion();
        assertThatThrownBy(() -> labor.update(false, 1, LocalTime.of(5, 0), 13, v, admin.getEmployeeNo()))
                .isInstanceOf(BusinessRuleException.class).hasMessageContaining("0〜12");
        assertThatThrownBy(() -> labor.update(false, 1, LocalTime.of(5, 0), -1, v, admin.getEmployeeNo()))
                .isInstanceOf(BusinessRuleException.class);
        labor.update(false, 1, LocalTime.of(5, 0), 12, v, admin.getEmployeeNo());
        assertThat(labor.current().getCompensatoryDeadlineMonths()).isEqualTo(12);
        labor.update(true, 1, LocalTime.of(5, 0), labor.current().getVersion(), admin.getEmployeeNo());
        assertThat(labor.current().getCompensatoryDeadlineMonths()).isEqualTo(12);
    }

    /** 設定の画面：期限を省略した送信は、いまの値のまま。空や整数でない値は、保存せずにメッセージを出す。 */
    @Test
    void settingsScreenHandlesOmittedAndInvalidDeadline() throws Exception {
        long v = labor.current().getVersion();
        mvc.perform(post("/masters/labor-agreement").with(as(admin)).with(csrf()).param("yearStartMonth", "1")
                .param("dayBoundary", "05:00").param("version", String.valueOf(v)))
                .andExpect(status().is3xxRedirection());
        assertThat(labor.current().getCompensatoryDeadlineMonths()).isEqualTo(3);
        v = labor.current().getVersion();
        mvc.perform(post("/masters/labor-agreement").with(as(admin)).with(csrf()).param("yearStartMonth", "1")
                .param("dayBoundary", "05:00").param("deadlineMonths", "").param("version", String.valueOf(v)))
                .andExpect(flash().attribute("error", containsString("0〜12")));
        mvc.perform(post("/masters/labor-agreement").with(as(admin)).with(csrf()).param("yearStartMonth", "1")
                .param("dayBoundary", "05:00").param("deadlineMonths", "99").param("version", String.valueOf(v)))
                .andExpect(flash().attribute("error", containsString("0〜12")));
        assertThat(labor.current().getCompensatoryDeadlineMonths()).isEqualTo(3);
    }

    /** 設定の画面：期限を保存できる。 */
    @Test
    void settingsScreenSavesDeadline() throws Exception {
        mvc.perform(get("/masters/labor-agreement").with(as(admin))).andExpect(status().isOk())
                .andExpect(content().string(containsString("代休を取れる期限")));
        mvc.perform(post("/masters/labor-agreement").with(as(admin)).with(csrf()).param("yearStartMonth", "1")
                .param("dayBoundary", "05:00").param("deadlineMonths", "6")
                .param("version", String.valueOf(labor.current().getVersion()))).andExpect(status().is3xxRedirection());
        assertThat(labor.current().getCompensatoryDeadlineMonths()).isEqualTo(6);
    }
}
