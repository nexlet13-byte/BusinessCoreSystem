package jp.businesscore.attendance;

import static org.assertj.core.api.Assertions.assertThat;

import jp.businesscore.attendance.master.MasterExceptionHandler;
import org.junit.jupiter.api.Test;
import org.springframework.dao.DataIntegrityViolationException;
import org.springframework.mock.web.MockHttpServletRequest;
import org.springframework.orm.ObjectOptimisticLockingFailureException;
import org.springframework.web.servlet.DispatcherServlet;
import org.springframework.web.servlet.FlashMap;

/** 同時の更新・登録の例外が、500 でなく、元の一覧へのメッセージ付きの戻りになることを確かめる（DB なしの単体テスト）。 */
class MasterExceptionHandlerTest {

    /** 試験対象。 */
    private final MasterExceptionHandler handler = new MasterExceptionHandler();

    /**
     * 出力用のフラッシュマップを持つリクエストを作る。
     *
     * @param uri リクエストの URI
     * @return リクエスト
     */
    private static MockHttpServletRequest request(String uri) {
        MockHttpServletRequest request = new MockHttpServletRequest("POST", uri);
        request.setAttribute(DispatcherServlet.OUTPUT_FLASH_MAP_ATTRIBUTE, new FlashMap());
        return request;
    }

    /** 楽観ロックの失敗は、「他の人が同時に更新」のメッセージで、その画面の一覧へ戻す。 */
    @Test
    void optimisticLockFailureRedirectsWithMessage() {
        MockHttpServletRequest request = request("/masters/employees/5");

        String view = handler.handleConcurrentChange(new ObjectOptimisticLockingFailureException("x", null), request);

        assertThat(view).isEqualTo("redirect:/masters/employees");
        FlashMap flash = (FlashMap) request.getAttribute(DispatcherServlet.OUTPUT_FLASH_MAP_ATTRIBUTE);
        assertThat(flash.get("error")).asString().contains("他の人が同時に更新");
    }

    /** 一意制約の違反は、「同時に登録された」のメッセージで戻す。画面ごとの戻り先が違う。 */
    @Test
    void integrityViolationRedirectsToTheRightSection() {
        String[][] cases = {
            {"/masters/employees", "redirect:/masters/employees"},
            {"/masters/work-patterns/3", "redirect:/masters/work-patterns"},
            {"/masters/holidays/delete", "redirect:/masters/holidays"},
            {"/account/password", "redirect:/account/password"},
            {"/approvals/4/approve", "redirect:/approvals"},
            {"/requests/4/withdraw", "redirect:/requests"},
            {"/punch/in", "redirect:/punch"},
            {"/somewhere-else", "redirect:/"},
        };
        for (String[] c : cases) {
            MockHttpServletRequest request = request(c[0]);
            String view = handler.handleConcurrentChange(new DataIntegrityViolationException("dup"), request);
            assertThat(view).as(c[0]).isEqualTo(c[1]);
            FlashMap flash = (FlashMap) request.getAttribute(DispatcherServlet.OUTPUT_FLASH_MAP_ATTRIBUTE);
            assertThat(flash.get("error")).asString().contains("同時に登録された");
        }
    }
}
