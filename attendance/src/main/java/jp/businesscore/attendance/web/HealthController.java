package jp.businesscore.attendance.web;

import java.util.List;
import org.springframework.dao.DataAccessException;
import org.springframework.jdbc.core.JdbcTemplate;
import org.springframework.stereotype.Controller;
import org.springframework.ui.Model;
import org.springframework.web.bind.annotation.GetMapping;

/** 動作確認の画面。データベースにつながるか、マイグレーションがどこまで進んだかを表示する。 */
@Controller
public class HealthController {

    private final JdbcTemplate jdbc;

    /**
     * コントローラーを作る。
     *
     * @param jdbc データベースへの問い合わせ
     */
    public HealthController(JdbcTemplate jdbc) {
        this.jdbc = jdbc;
    }

    /**
     * 動作確認の画面を表示する。
     *
     * @param model 画面に渡す値（dbOk: 接続できたか、migrationVersion: 適用済みの最新の版）
     * @return テンプレート名
     */
    @GetMapping("/health")
    public String health(Model model) {
        boolean ok;
        String version = null;
        try {
            ok = Integer.valueOf(1).equals(jdbc.queryForObject("select 1", Integer.class));
            List<String> versions = jdbc.queryForList(
                    "select version from flyway_schema_history where success order by installed_rank desc limit 1",
                    String.class);
            version = versions.isEmpty() ? null : versions.get(0);
        } catch (DataAccessException e) {
            ok = false;
        }
        model.addAttribute("dbOk", ok);
        model.addAttribute("migrationVersion", version);
        return "health";
    }
}
