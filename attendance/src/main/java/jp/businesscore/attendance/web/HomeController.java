package jp.businesscore.attendance.web;

import org.springframework.stereotype.Controller;
import org.springframework.web.bind.annotation.GetMapping;

/** ホーム画面（J2 以降で、打刻などへの入口になる）。 */
@Controller
public class HomeController {

    /**
     * ホーム画面を表示する。
     *
     * @return テンプレート名
     */
    @GetMapping("/")
    public String home() {
        return "home";
    }
}
