package jp.businesscore.attendance;

import static org.hamcrest.Matchers.containsString;
import static org.hamcrest.Matchers.not;
import static org.hamcrest.Matchers.startsWith;
import static org.springframework.security.test.web.servlet.request.SecurityMockMvcRequestPostProcessors.csrf;
import static org.springframework.security.test.web.servlet.request.SecurityMockMvcRequestPostProcessors.user;
import static org.springframework.test.web.servlet.request.MockMvcRequestBuilders.get;
import static org.springframework.test.web.servlet.request.MockMvcRequestBuilders.post;
import static org.springframework.test.web.servlet.result.MockMvcResultMatchers.content;
import static org.springframework.test.web.servlet.result.MockMvcResultMatchers.flash;
import static org.springframework.test.web.servlet.result.MockMvcResultMatchers.redirectedUrl;
import static org.springframework.test.web.servlet.result.MockMvcResultMatchers.redirectedUrlPattern;
import static org.springframework.test.web.servlet.result.MockMvcResultMatchers.status;

import java.time.LocalDate;
import jp.businesscore.attendance.employee.Employee;
import jp.businesscore.attendance.employee.EmployeeService;
import jp.businesscore.attendance.employee.Role;
import jp.businesscore.attendance.punch.PunchService;
import jp.businesscore.attendance.request.CancelService;
import jp.businesscore.attendance.request.LeaveKind;
import jp.businesscore.attendance.request.LeaveService;
import jp.businesscore.attendance.request.LeaveUnit;
import jp.businesscore.attendance.request.OvertimeKind;
import jp.businesscore.attendance.request.OvertimeService;
import jp.businesscore.attendance.request.RequestService;
import jp.businesscore.attendance.workpattern.WorkPatternRepository;
import org.junit.jupiter.api.BeforeEach;
import org.junit.jupiter.api.Test;
import org.springframework.beans.factory.annotation.Autowired;
import org.springframework.boot.test.autoconfigure.web.servlet.AutoConfigureMockMvc;
import org.springframework.boot.test.context.SpringBootTest;
import org.springframework.context.annotation.Import;
import org.springframework.test.web.servlet.MockMvc;
import org.springframework.test.web.servlet.request.RequestPostProcessor;

/** 休暇の申請・取消の申請の画面を確かめる。 */
@SpringBootTest
@AutoConfigureMockMvc
@Import({PostgresTestConfig.class, MutableClock.Config.class, TestRoutes.Config.class})
class RequestLeaveControllerTest {

    /** 試験の日（月曜日）。 */
    private static final LocalDate MON = LocalDate.of(2027, 8, 2);

    /** 画面の呼び出しに使う MockMvc。 */
    @Autowired
    private MockMvc mvc;

    /** 取消のサービス。 */
    @Autowired
    private CancelService cancels;

    /** 休暇のサービス。 */
    @Autowired
    private LeaveService leaves;

    /** 時間外・休日労働のサービス。 */
    @Autowired
    private OvertimeService overtimes;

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

    /** 動かせる時計。 */
    @Autowired
    private MutableClock clock;

    /** 補助。 */
    private RequestFixtures fx;

    /** 上長。 */
    private Employee boss;

    /** 申請者。 */
    private Employee e;

    /** 試験ごとに、時計を決め、社員を作る。 */
    @BeforeEach
    void setUp() {
        fx = new RequestFixtures(employeeService, patterns, punch, clock);
        clock.set(2026, 12, 25, 12, 0);
        boss = fx.employee(Role.APPROVER, null);
        e = fx.employee(Role.EMPLOYEE, boss);
    }

    /**
     * 社員としてログインした状態にする。
     *
     * @param who 社員
     * @return リクエストの後処理
     */
    private RequestPostProcessor as(Employee who) {
        return user(who.getEmployeeNo()).roles(who.getRole().name());
    }

    /** 一覧に、休暇の申請の入口がある。入力画面が開ける。 */
    @Test
    void formIsReachable() throws Exception {
        mvc.perform(get("/requests").with(as(e))).andExpect(status().isOk())
                .andExpect(content().string(containsString("休暇を申請")));
        mvc.perform(get("/requests/leave/new").with(as(e))).andExpect(status().isOk())
                .andExpect(content().string(containsString("年次有給休暇")))
                .andExpect(content().string(containsString("午前休")));
    }

    /** 休暇を申請すると詳細へ移り、内容と承認ルートが出る。CSRF がなければ拒否される。 */
    @Test
    void submitShowsDetail() throws Exception {
        mvc.perform(post("/requests/leave").with(as(e)).param("kind", "PAID").param("unit", "FULL")
                .param("start", MON.toString()).param("end", MON.plusDays(1).toString()).param("reason", "私用"))
                .andExpect(status().isForbidden());

        String location = mvc.perform(post("/requests/leave").with(as(e)).with(csrf()).param("kind", "PAID")
                .param("unit", "FULL").param("start", MON.toString()).param("end", MON.plusDays(1).toString())
                .param("reason", "私用")).andExpect(redirectedUrlPattern("/requests/*"))
                .andExpect(flash().attribute("message", containsString("申請しました"))).andReturn().getResponse()
                .getRedirectedUrl();
        mvc.perform(get(location).with(as(e))).andExpect(status().isOk())
                .andExpect(content().string(containsString("年次有給休暇 2027/8/2〜2027/8/3（2日）")))
                .andExpect(content().string(containsString("休暇")));
    }

    /** 入力の誤りは、入力を残したまま、メッセージつきで入力画面に戻る。 */
    @Test
    void invalidInputKeepsValues() throws Exception {
        mvc.perform(post("/requests/leave").with(as(e)).with(csrf()).param("kind", "").param("unit", "FULL")
                .param("start", MON.toString()).param("reason", "家族の用事"))
                .andExpect(status().isOk()).andExpect(content().string(containsString("休暇の種類を選んでください")))
                .andExpect(content().string(containsString("家族の用事")));
        mvc.perform(post("/requests/leave").with(as(e)).with(csrf()).param("kind", "PAID").param("unit", "FULL")
                .param("start", "2027-13-45").param("reason", "x")).andExpect(status().isOk())
                .andExpect(content().string(containsString("開始日を入力してください")));
        mvc.perform(post("/requests/leave").with(as(e)).with(csrf()).param("kind", "PAID").param("unit", "AM")
                .param("start", MON.toString()).param("end", MON.plusDays(2).toString()).param("reason", "x"))
                .andExpect(status().isOk()).andExpect(content().string(containsString("1日だけ")));
    }

    /** 確定した休暇の詳細に取消の入口が出て、取消を申請できる。2回目と他人は、メッセージつきで戻される。 */
    @Test
    void cancelFromScreen() throws Exception {
        Long leave = leaves.submit(e.getEmployeeNo(), LeaveKind.PAID, LeaveUnit.FULL, MON, MON, "私用");
        mvc.perform(get("/requests/" + leave).with(as(e))).andExpect(status().isOk())
                .andExpect(content().string(not(containsString("取消を申請する"))));
        requests.approve(leave, requests.get(leave, e.getEmployeeNo()).version(), boss.getEmployeeNo(), null);

        mvc.perform(get("/requests/" + leave).with(as(e))).andExpect(status().isOk())
                .andExpect(content().string(containsString("取消を申請する")));
        mvc.perform(get("/requests/" + leave).with(as(boss))).andExpect(status().isOk())
                .andExpect(content().string(not(containsString("取消を申請する"))));

        mvc.perform(post("/requests/" + leave + "/cancel").with(as(e)).param("reason", "予定が変わった"))
                .andExpect(status().isForbidden());
        String location = mvc.perform(post("/requests/" + leave + "/cancel").with(as(e)).with(csrf())
                .param("reason", "予定が変わった")).andExpect(redirectedUrlPattern("/requests/*"))
                .andExpect(flash().attribute("message", containsString("取消を申請しました"))).andReturn().getResponse()
                .getRedirectedUrl();
        mvc.perform(get(location).with(as(e))).andExpect(status().isOk())
                .andExpect(content().string(containsString("取り消す申請")));

        mvc.perform(post("/requests/" + leave + "/cancel").with(as(e)).with(csrf()).param("reason", "もう一度"))
                .andExpect(redirectedUrl("/requests/" + leave))
                .andExpect(flash().attribute("error", containsString("申請中の取消")));
        Employee stranger = fx.employee(Role.APPROVER, null);
        mvc.perform(post("/requests/" + leave + "/cancel").with(as(stranger)).with(csrf()).param("reason", "他人"))
                .andExpect(redirectedUrl("/requests")).andExpect(flash().attribute("error", startsWith("取り消す申請")));
    }

    /** 取り消された休暇は、一覧でも「取消済み」と分かる。入力エラーで再表示した画面のアドレスを開き直しても開ける。 */
    @Test
    void listMarksCancelledLeaveAndErrorPageUrlReopens() throws Exception {
        Long leave = leaves.submit(e.getEmployeeNo(), LeaveKind.PAID, LeaveUnit.FULL, MON, MON, "私用");
        requests.approve(leave, requests.get(leave, e.getEmployeeNo()).version(), boss.getEmployeeNo(), null);
        mvc.perform(get("/requests").with(as(e))).andExpect(content().string(not(containsString("取消済み"))));
        Long cancel = cancels.submit(e.getEmployeeNo(), leave, "予定が変わった");
        requests.approve(cancel, requests.get(cancel, e.getEmployeeNo()).version(), boss.getEmployeeNo(), null);

        mvc.perform(get("/requests").with(as(e))).andExpect(status().isOk())
                .andExpect(content().string(containsString("取消済み")));
        mvc.perform(get("/requests/leave").with(as(e))).andExpect(status().isOk());
    }

    /** 不正な種類・単位は入力エラーになり、理由の HTML はエスケープされる。 */
    @Test
    void invalidEnumsAndEscaping() throws Exception {
        mvc.perform(post("/requests/leave").with(as(e)).with(csrf()).param("kind", "NOPE").param("unit", "FULL")
                .param("start", MON.toString()).param("reason", "<script>alert(1)</script>"))
                .andExpect(status().isOk()).andExpect(content().string(containsString("種類")))
                .andExpect(content().string(not(containsString("<script>alert(1)"))))
                .andExpect(content().string(containsString("&lt;script&gt;")));
        mvc.perform(post("/requests/leave").with(as(e)).with(csrf()).param("kind", "PAID").param("unit", "NOPE")
                .param("start", MON.toString()).param("reason", "x")).andExpect(status().isOk())
                .andExpect(content().string(containsString("単位")));
    }

    /** 時間外・休日労働の入力画面が開け（アドレスを開き直しても開ける）、申請すると詳細へ移る。CSRF がなければ拒否される。 */
    @Test
    void overtimeFormAndSubmit() throws Exception {
        mvc.perform(get("/requests").with(as(e))).andExpect(content().string(containsString("時間外・休日労働を申請")));
        mvc.perform(get("/requests/overtime/new").with(as(e))).andExpect(status().isOk())
                .andExpect(content().string(containsString("休日労働")));
        mvc.perform(get("/requests/overtime").with(as(e))).andExpect(status().isOk());

        mvc.perform(post("/requests/overtime").with(as(e)).param("kind", "OVERTIME").param("date", MON.toString())
                .param("start", "18:00").param("end", "21:30").param("reason", "繁忙")).andExpect(status().isForbidden());
        String location = mvc.perform(post("/requests/overtime").with(as(e)).with(csrf()).param("kind", "OVERTIME")
                .param("date", MON.toString()).param("start", "18:00").param("end", "21:30").param("reason", "繁忙"))
                .andExpect(redirectedUrlPattern("/requests/*"))
                .andExpect(flash().attribute("message", containsString("申請しました"))).andReturn().getResponse()
                .getRedirectedUrl();
        mvc.perform(get(location).with(as(e))).andExpect(status().isOk())
                .andExpect(content().string(containsString("時間外 2027/8/2 18:00〜21:30（3時間30分・事前）")));
    }

    /** 入力の誤りは、入力を残してメッセージつきで戻る。不正な種類・時刻、理由の HTML のエスケープ。 */
    @Test
    void overtimeInvalidInput() throws Exception {
        mvc.perform(post("/requests/overtime").with(as(e)).with(csrf()).param("kind", "NOPE")
                .param("date", MON.toString()).param("start", "18:00").param("end", "20:00")
                .param("reason", "<script>alert(1)</script>")).andExpect(status().isOk())
                .andExpect(content().string(containsString("種類")))
                .andExpect(content().string(not(containsString("<script>alert(1)"))))
                .andExpect(content().string(containsString("&lt;script&gt;")));
        mvc.perform(post("/requests/overtime").with(as(e)).with(csrf()).param("kind", "OVERTIME")
                .param("date", MON.toString()).param("start", "25:00").param("end", "20:00").param("reason", "x"))
                .andExpect(status().isOk()).andExpect(content().string(containsString("開始の時刻")));
        // 休日に時間外
        mvc.perform(post("/requests/overtime").with(as(e)).with(csrf()).param("kind", "OVERTIME")
                .param("date", MON.plusDays(5).toString()).param("start", "09:00").param("end", "12:00")
                .param("reason", "家族の用事")).andExpect(status().isOk())
                .andExpect(content().string(containsString("勤務日にだけ")))
                .andExpect(content().string(containsString("家族の用事")));
    }

    /** 確定した時間外の詳細に取消の入口が出て、取消を申請できる。取消の画面は元の内容を出す。 */
    @Test
    void overtimeCancelFromScreen() throws Exception {
        Long id = overtimes.submit(e.getEmployeeNo(), OvertimeKind.OVERTIME, MON, java.time.LocalTime.of(18, 0),
                java.time.LocalTime.of(20, 0), "繁忙");
        requests.approve(id, requests.get(id, e.getEmployeeNo()).version(), boss.getEmployeeNo(), null);
        mvc.perform(get("/requests/" + id).with(as(e))).andExpect(content().string(containsString("取消を申請する")));

        String location = mvc.perform(post("/requests/" + id + "/cancel").with(as(e)).with(csrf())
                .param("reason", "不要になった")).andExpect(redirectedUrlPattern("/requests/*"))
                .andExpect(flash().attribute("message", containsString("取消を申請しました"))).andReturn().getResponse()
                .getRedirectedUrl();
        mvc.perform(get(location).with(as(e))).andExpect(status().isOk())
                .andExpect(content().string(containsString("取り消す申請")))
                .andExpect(content().string(containsString("時間外 2027/8/2 18:00〜20:00")));
        mvc.perform(post("/requests/" + id + "/cancel").with(as(e)).with(csrf()).param("reason", "もう一度"))
                .andExpect(redirectedUrl("/requests/" + id)).andExpect(flash().attribute("error",
                        containsString("申請中の取消")));
    }

    /** 承認待ちの一覧に、休暇の申請が出る。 */
    @Test
    void approverSeesLeaveInList() throws Exception {
        leaves.submit(e.getEmployeeNo(), LeaveKind.SPECIAL, LeaveUnit.PM, MON.plusDays(7), MON.plusDays(7), "慶弔");
        mvc.perform(get("/approvals").with(as(boss))).andExpect(status().isOk())
                .andExpect(content().string(containsString("特別休暇 2027/8/9 午後休（0.5日）")));
    }
}
