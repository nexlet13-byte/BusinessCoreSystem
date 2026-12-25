package jp.businesscore.attendance;

import static org.assertj.core.api.Assertions.assertThat;
import static org.mockito.ArgumentMatchers.anyString;
import static org.mockito.ArgumentMatchers.eq;
import static org.mockito.Mockito.mock;
import static org.mockito.Mockito.when;

import java.util.List;
import jp.businesscore.attendance.web.HealthController;
import org.junit.jupiter.api.Test;
import org.springframework.dao.DataAccessResourceFailureException;
import org.springframework.jdbc.core.JdbcTemplate;
import org.springframework.ui.ConcurrentModel;
import org.springframework.ui.Model;

/** 動作確認の画面の、データベースの状態による表示の違い（DB なしの単体テスト）。 */
class HealthControllerTest {

    /** 問い合わせが成功すれば、接続できたことと、最新の版を渡す。 */
    @Test
    void reportsConnectionAndVersion() {
        JdbcTemplate jdbc = mock(JdbcTemplate.class);
        when(jdbc.queryForObject("select 1", Integer.class)).thenReturn(1);
        when(jdbc.queryForList(anyString(), eq(String.class))).thenReturn(List.of("7"));
        Model model = new ConcurrentModel();

        String view = new HealthController(jdbc).health(model);

        assertThat(view).isEqualTo("health");
        assertThat(model.getAttribute("dbOk")).isEqualTo(true);
        assertThat(model.getAttribute("migrationVersion")).isEqualTo("7");
    }

    /** 接続できなければ、dbOk は false で、版も取れない。 */
    @Test
    void reportsFailureWhenDatabaseIsDown() {
        JdbcTemplate jdbc = mock(JdbcTemplate.class);
        when(jdbc.queryForObject("select 1", Integer.class))
                .thenThrow(new DataAccessResourceFailureException("down"));
        when(jdbc.queryForList(anyString(), eq(String.class)))
                .thenThrow(new DataAccessResourceFailureException("down"));
        Model model = new ConcurrentModel();

        new HealthController(jdbc).health(model);

        assertThat(model.getAttribute("dbOk")).isEqualTo(false);
        assertThat(model.getAttribute("migrationVersion")).isNull();
    }

    /** 接続はできて、版だけ取れないときは、接続できたと表示し、版は空にする。 */
    @Test
    void connectedButVersionUnavailable() {
        JdbcTemplate jdbc = mock(JdbcTemplate.class);
        when(jdbc.queryForObject("select 1", Integer.class)).thenReturn(1);
        when(jdbc.queryForList(anyString(), eq(String.class)))
                .thenThrow(new DataAccessResourceFailureException("no table"));
        Model model = new ConcurrentModel();

        new HealthController(jdbc).health(model);

        assertThat(model.getAttribute("dbOk")).isEqualTo(true);
        assertThat(model.getAttribute("migrationVersion")).isNull();
    }
}
