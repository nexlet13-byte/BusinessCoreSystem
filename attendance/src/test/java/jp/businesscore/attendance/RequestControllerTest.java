package jp.businesscore.attendance;

import static org.assertj.core.api.Assertions.assertThat;
import static org.hamcrest.Matchers.containsString;
import static org.hamcrest.Matchers.not;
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
import jp.businesscore.attendance.employee.EmployeeRepository;
import jp.businesscore.attendance.employee.EmployeeService;
import jp.businesscore.attendance.employee.Role;
import jp.businesscore.attendance.punch.PunchService;
import jp.businesscore.attendance.request.RequestService;
import jp.businesscore.attendance.request.RequestStatus;
import jp.businesscore.attendance.workpattern.WorkPatternRepository;
import org.junit.jupiter.api.AfterEach;
import org.junit.jupiter.api.BeforeEach;
import org.junit.jupiter.api.Test;
import org.springframework.beans.factory.annotation.Autowired;
import org.springframework.boot.test.autoconfigure.web.servlet.AutoConfigureMockMvc;
import org.springframework.boot.test.context.SpringBootTest;
import org.springframework.context.annotation.Import;
import org.springframework.test.web.servlet.MockMvc;
import org.springframework.test.web.servlet.MvcResult;
import org.springframework.test.web.servlet.request.RequestPostProcessor;

/** 申請・承認の画面（ログイン必須、権限、申請から承認までの流れ、他人の申請が見えないこと）を確かめる。 */
@SpringBootTest
@AutoConfigureMockMvc
@Import({PostgresTestConfig.class, MutableClock.Config.class, TestRoutes.Config.class})
class RequestControllerTest {

    /** 試験の日。 */
    private static final LocalDate DAY = LocalDate.of(2026, 12, 24);

    /** 画面の呼び出しに使う MockMvc。 */
    @Autowired
    private MockMvc mvc;

    /** 申請のサービス。 */
    @Autowired
    private RequestService service;

    /** 打刻のサービス。 */
    @Autowired
    private PunchService punch;

    /** 社員のサービス。 */
    @Autowired
    private EmployeeService employeeService;

    /** 社員のリポジトリ。 */
    @Autowired
    private EmployeeRepository employees;

    /** 勤務区分のリポジトリ。 */
    @Autowired
    private WorkPatternRepository patterns;

    /** 動かせる時計。 */
    @Autowired
    private MutableClock clock;

    /** 切り替えられる承認ルート。 */
    @Autowired
    private TestRoutes routes;

    /** 補助。 */
    private RequestFixtures fx;

    /** 上長（承認者）。 */
    private Employee boss;

    /** 申請者。 */
    private Employee member;

    /** 試験ごとに、上長と部下を作り、時計を決める。 */
    @BeforeEach
    void setUp() {
        fx = new RequestFixtures(employeeService, patterns, punch, clock);
        routes.reset();
        boss = fx.employee(Role.APPROVER, null);
        member = fx.employee(Role.EMPLOYEE, boss);
        clock.set(2026, 12, 25, 12, 0);
    }

    /** ルートを戻す。 */
    @AfterEach
    void tearDown() {
        routes.reset();
    }

    /**
     * 社員としてログインした状態にする。
     *
     * @param e 社員
     * @return リクエストの後処理
     */
    private RequestPostProcessor as(Employee e) {
        return user(e.getEmployeeNo()).roles(e.getRole().name());
    }

    /**
     * 打刻漏れの申請を画面から出し、申請の主キーを返す。
     *
     * @param applicant 申請者
     * @return 申請の主キー
     * @throws Exception 呼び出しに失敗したとき
     */
    private Long submitViaScreen(Employee applicant) throws Exception {
        return submitViaScreen(applicant, 9, 18);
    }

    /**
     * 打刻漏れの申請を、指定の時刻で画面から出し、申請の主キーを返す。
     *
     * @param applicant 申請者
     * @param inH       出勤の時
     * @param outH      退勤の時
     * @return 申請の主キー
     * @throws Exception 呼び出しに失敗したとき
     */
    private Long submitViaScreen(Employee applicant, int inH, int outH) throws Exception {
        MvcResult r = mvc.perform(post("/requests").with(as(applicant)).with(csrf())
                .param("clockIn", DAY + String.format("T%02d:00", inH)).param("clockOut", DAY
                        + String.format("T%02d:00", outH)).param("reason", "し忘れ"))
                .andExpect(redirectedUrlPattern("/requests/*")).andReturn();
        String url = r.getResponse().getRedirectedUrl();
        return Long.valueOf(url.substring(url.lastIndexOf('/') + 1));
    }

    /** 未ログインでは、申請・承認の画面はログイン画面へ移る。 */
    @Test
    void requiresLogin() throws Exception {
        for (String url : new String[] {"/requests", "/requests/new", "/requests/1", "/approvals"}) {
            mvc.perform(get(url)).andExpect(redirectedUrl("http://localhost/login"));
        }
    }

    /** 承認の画面は、承認者と管理者だけ。社員は 403。承認の操作も同じ。 */
    @Test
    void approvalsAreForApproversOnly() throws Exception {
        mvc.perform(get("/approvals").with(as(member))).andExpect(status().isForbidden());
        mvc.perform(post("/approvals/1/approve").with(as(member)).with(csrf()).param("version", "0"))
                .andExpect(status().isForbidden());
        mvc.perform(get("/approvals").with(as(boss))).andExpect(status().isOk());
        mvc.perform(get("/approvals").with(as(fx.employee(Role.ADMIN, null)))).andExpect(status().isOk());
    }

    /** 申請から承認まで：社員が申請→承認者の一覧に出る→承認→申請者の詳細が承認済みになる。 */
    @Test
    void submitThenApprove() throws Exception {
        Long id = submitViaScreen(member);

        mvc.perform(get("/requests/" + id).with(as(member))).andExpect(status().isOk())
                .andExpect(content().string(containsString("申請中")))
                .andExpect(content().string(containsString("取り下げる")))
                .andExpect(content().string(not(containsString("承認する"))));
        mvc.perform(get("/approvals").with(as(boss))).andExpect(content().string(containsString("確認する")))
                .andExpect(content().string(containsString("/requests/" + id)));
        mvc.perform(get("/requests/" + id).with(as(boss))).andExpect(content().string(containsString("承認する")))
                .andExpect(content().string(containsString("差戻す")));

        long version = service.get(id, member.getEmployeeNo()).version();
        mvc.perform(post("/approvals/" + id + "/approve").with(as(boss)).with(csrf()).param("version",
                String.valueOf(version)).param("comment", "OK")).andExpect(redirectedUrl("/approvals"))
                .andExpect(flash().attribute("message", "承認しました。"));

        assertThat(service.get(id, member.getEmployeeNo()).status()).isEqualTo(RequestStatus.APPROVED);
        mvc.perform(get("/approvals").with(as(boss))).andExpect(content().string(not(containsString("/requests/" + id))));
        mvc.perform(get("/requests").with(as(member))).andExpect(content().string(containsString("承認済み")));
    }

    /** 他人の申請の詳細は、404（存在を知らせない）。他の承認者の部下の申請は、承認の一覧にも出ない。 */
    @Test
    void othersCannotSeeRequest() throws Exception {
        Long id = submitViaScreen(member);
        Employee stranger = fx.employee(Role.APPROVER, null);
        Employee colleague = fx.employee(Role.EMPLOYEE, boss);

        mvc.perform(get("/requests/" + id).with(as(stranger))).andExpect(status().isNotFound());
        mvc.perform(get("/requests/" + id).with(as(colleague))).andExpect(status().isNotFound());
        mvc.perform(get("/approvals").with(as(stranger))).andExpect(content().string(not(containsString("/requests/" + id))));
    }

    /** 差戻しにはコメントが要る。コメントなしなら、メッセージを出して詳細に戻り、申請中のまま。 */
    @Test
    void rejectWithoutCommentShowsError() throws Exception {
        Long id = submitViaScreen(member);
        long version = service.get(id, member.getEmployeeNo()).version();

        mvc.perform(post("/approvals/" + id + "/reject").with(as(boss)).with(csrf())
                .param("version", String.valueOf(version)).param("comment", " "))
                .andExpect(redirectedUrl("/requests/" + id)).andExpect(flash().attributeExists("error"));
        assertThat(service.get(id, member.getEmployeeNo()).status()).isEqualTo(RequestStatus.PENDING);

        mvc.perform(post("/approvals/" + id + "/reject").with(as(boss)).with(csrf())
                .param("version", String.valueOf(version)).param("comment", "違います"))
                .andExpect(redirectedUrl("/approvals")).andExpect(flash().attribute("message", "差戻しました。"));
        assertThat(service.get(id, member.getEmployeeNo()).status()).isEqualTo(RequestStatus.REJECTED);
    }

    /** 版が古いと、承認は断られ、メッセージが出る。 */
    @Test
    void staleVersionShowsError() throws Exception {
        Long id = submitViaScreen(member);

        mvc.perform(post("/approvals/" + id + "/approve").with(as(boss)).with(csrf()).param("version", "99"))
                .andExpect(redirectedUrl("/requests/" + id))
                .andExpect(flash().attribute("error", containsString("他の人が先に")));
        assertThat(service.get(id, member.getEmployeeNo()).status()).isEqualTo(RequestStatus.PENDING);
    }

    /** 申請者本人は、取り下げられる。他人の取下げは、メッセージが出て、変わらない。 */
    @Test
    void withdrawByApplicantOnly() throws Exception {
        Long id = submitViaScreen(member);

        mvc.perform(post("/requests/" + id + "/withdraw").with(as(boss)).with(csrf()))
                .andExpect(flash().attributeExists("error"));
        assertThat(service.get(id, member.getEmployeeNo()).status()).isEqualTo(RequestStatus.PENDING);
        mvc.perform(post("/requests/" + id + "/withdraw").with(as(member)).with(csrf()))
                .andExpect(flash().attribute("message", "取り下げました。"));
        assertThat(service.get(id, member.getEmployeeNo()).status()).isEqualTo(RequestStatus.WITHDRAWN);
    }

    /** 入力に誤りがあれば、入力を残して入力画面に戻る（日時が読めない・理由がない）。CSRF がなければ拒否する。 */
    @Test
    void invalidInputReturnsForm() throws Exception {
        mvc.perform(post("/requests").with(as(member)).param("clockIn", DAY + "T09:00")
                .param("clockOut", DAY + "T18:00").param("reason", "x")).andExpect(status().isForbidden());
        mvc.perform(post("/requests").with(as(member)).with(csrf()).param("clockIn", "abc")
                .param("clockOut", DAY + "T18:00").param("reason", "残る理由"))
                .andExpect(status().isOk()).andExpect(content().string(containsString("日時を入力")))
                .andExpect(content().string(containsString("残る理由")));
        mvc.perform(post("/requests").with(as(member)).with(csrf()).param("clockIn", DAY + "T09:00")
                .param("clockOut", DAY + "T18:00").param("reason", " "))
                .andExpect(status().isOk()).andExpect(content().string(containsString("理由")));
    }

    /** 打刻の画面から、修正の申請の入力画面へ行ける（いまの時刻が入っている）。他人の記録は指定できない。 */
    @Test
    void correctionFormFromPunchPage() throws Exception {
        Long sessionId = fx.closedSession(member.getEmployeeNo(), DAY.atTime(9, 0), DAY.atTime(18, 0));
        clock.set(2026, 12, 25, 12, 0);
        Employee other = fx.employee(Role.EMPLOYEE, boss);

        mvc.perform(get("/punch").with(as(member)).param("month", "2026-12"))
                .andExpect(content().string(containsString("/requests/new?sessionId=" + sessionId)));
        mvc.perform(get("/requests/new").with(as(member)).param("sessionId", String.valueOf(sessionId)))
                .andExpect(status().isOk()).andExpect(content().string(containsString(DAY + "T09:00")))
                .andExpect(content().string(containsString("打刻の修正を申請")));
        mvc.perform(get("/requests/new").with(as(other)).param("sessionId", String.valueOf(sessionId)))
                .andExpect(content().string(containsString("見つかりません")))
                .andExpect(content().string(containsString("打刻漏れを申請")));
    }

    /**
     * 見てよくない人・存在しない申請への POST は、どれも同じ応答（メッセージ付きで一覧へ）で、存在を知らせない。
     * 取り下げられた申請を承認しようとした元の担当者も、承認の一覧に戻される。
     */
    @Test
    void failureRedirectsAndHiddenRequests() throws Exception {
        Long id = submitViaScreen(member);
        Employee stranger = fx.employee(Role.APPROVER, null);
        long version = service.get(id, member.getEmployeeNo()).version();

        mvc.perform(post("/approvals/" + id + "/approve").with(as(stranger)).with(csrf())
                .param("version", String.valueOf(version))).andExpect(redirectedUrl("/approvals"))
                .andExpect(flash().attribute("error", containsString("見つからない")));
        mvc.perform(post("/approvals/" + (id + 100000) + "/approve").with(as(stranger)).with(csrf())
                .param("version", "0")).andExpect(redirectedUrl("/approvals"))
                .andExpect(flash().attribute("error", containsString("見つからない")));
        mvc.perform(post("/approvals/" + id + "/reject").with(as(stranger)).with(csrf())
                .param("version", String.valueOf(version)).param("comment", "x"))
                .andExpect(redirectedUrl("/approvals"));
        mvc.perform(post("/requests/" + id + "/withdraw").with(as(stranger)).with(csrf()))
                .andExpect(redirectedUrl("/requests")).andExpect(flash().attributeExists("error"));
        assertThat(service.get(id, member.getEmployeeNo()).status()).isEqualTo(RequestStatus.PENDING);

        mvc.perform(post("/requests/" + id + "/withdraw").with(as(member)).with(csrf()));
        mvc.perform(post("/approvals/" + id + "/approve").with(as(boss)).with(csrf())
                .param("version", String.valueOf(version)))
                .andExpect(redirectedUrl("/approvals")).andExpect(flash().attributeExists("error"));
    }

    /** 確定したあとの詳細は、直す前の記録の見出しを出し、取り下げた申請の段は「未処理」と出る。 */
    @Test
    void detailShowsBeforeRecordAndClosedSteps() throws Exception {
        Long sessionId = fx.closedSession(member.getEmployeeNo(), DAY.atTime(9, 0), DAY.atTime(18, 0));
        clock.set(2026, 12, 25, 12, 0);
        Long id = service.submitCorrection(member.getEmployeeNo(), sessionId,
                RequestFixtures.jst(DAY.atTime(8, 0)), RequestFixtures.jst(DAY.atTime(19, 0)), "早く着いた");
        service.approve(id, service.get(id, member.getEmployeeNo()).version(), boss.getEmployeeNo(), null);

        mvc.perform(get("/requests/" + id).with(as(member))).andExpect(content().string(containsString("直す前の記録")));

        Long other = submitViaScreen(member, 20, 21);
        mvc.perform(post("/requests/" + other + "/withdraw").with(as(member)).with(csrf()));
        mvc.perform(get("/requests/" + other).with(as(member))).andExpect(content().string(containsString("未処理")));
    }

    /** 管理者の代行は、画面でもコメントが必須で、承認待ちの一覧と詳細に「代行」と出る。代行のあと、履歴にも残る。 */
    @Test
    void adminProxyThroughScreens() throws Exception {
        Employee admin = fx.employee(Role.ADMIN, null);
        Long id = submitViaScreen(member);
        long version = service.get(id, member.getEmployeeNo()).version();

        mvc.perform(get("/approvals").with(as(admin))).andExpect(status().isOk())
                .andExpect(content().string(containsString("代行")));
        mvc.perform(get("/requests/" + id).with(as(admin))).andExpect(status().isOk())
                .andExpect(content().string(containsString("代行の理由・必須")));

        mvc.perform(post("/approvals/" + id + "/approve").with(as(admin)).with(csrf())
                .param("version", String.valueOf(version))).andExpect(redirectedUrl("/requests/" + id))
                .andExpect(flash().attribute("error", containsString("代行")));
        assertThat(service.get(id, member.getEmployeeNo()).status()).isEqualTo(RequestStatus.PENDING);

        mvc.perform(post("/approvals/" + id + "/approve").with(as(admin)).with(csrf())
                .param("version", String.valueOf(version)).param("comment", "上長が不在のため"))
                .andExpect(redirectedUrl("/approvals"));
        mvc.perform(get("/requests/" + id).with(as(member))).andExpect(status().isOk())
                .andExpect(content().string(containsString("上長が不在のため")))
                .andExpect(content().string(containsString("代行")));
    }
}
