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

    /** データベースへの問い合わせ。 */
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
     * @param model 画面に渡す値（dbOk: 接続できたか、migrationVersion: 適用済みの最新の版。取れなければ null）
     * @return テンプレート名
     */
    @GetMapping("/health")
    public String health(Model model) {
        model.addAttribute("dbOk", canConnect());
        model.addAttribute("migrationVersion", latestMigrationVersion());
        return "health";
    }

    /**
     * データベースに問い合わせできるかを返す。
     *
     * @return 接続できれば true
     */
    private boolean canConnect() {
        try {
            return Integer.valueOf(1).equals(jdbc.queryForObject("select 1", Integer.class));
        } catch (DataAccessException e) {
            return false;
        }
    }

    /**
     * 適用済みの最新のマイグレーションの版を返す。
     *
     * @return 版（取れなければ null）
     */
    private String latestMigrationVersion() {
        try {
            List<String> versions = jdbc.queryForList(
                    "select version from flyway_schema_history "
                            + "where success and version is not null order by installed_rank desc limit 1",
                    String.class);
            return versions.isEmpty() ? null : versions.get(0);
        } catch (DataAccessException e) {
            return null;
        }
    }
}
