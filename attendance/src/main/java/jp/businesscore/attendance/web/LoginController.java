package jp.businesscore.attendance.web;

import jp.businesscore.attendance.demo.DemoUserInitializer;
import org.springframework.beans.factory.annotation.Value;
import org.springframework.stereotype.Controller;
import org.springframework.ui.Model;
import org.springframework.web.bind.annotation.GetMapping;

/** ログイン画面。 */
@Controller
public class LoginController {

    /** デモログインを有効にするか。 */
    private final boolean demoEnabled;

    /**
     * コントローラーを作る。
     *
     * @param demoEnabled デモログインを有効にするか（{@code attendance.demo.enabled}）
     */
    public LoginController(@Value("${attendance.demo.enabled:false}") boolean demoEnabled) {
        this.demoEnabled = demoEnabled;
    }

    /**
     * ログイン画面を表示する。デモが有効なら、デモユーザーのボタンも出す。
     *
     * @param model 画面に渡す値
     * @return テンプレート名
     */
    @GetMapping("/login")
    public String login(Model model) {
        model.addAttribute("demoEnabled", demoEnabled);
        model.addAttribute("demoUsers", DemoUserInitializer.DEMO_USERS);
        return "login";
    }
}
