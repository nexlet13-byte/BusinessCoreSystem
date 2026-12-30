package jp.businesscore.attendance;

import static org.assertj.core.api.Assertions.assertThat;

import java.nio.file.Files;
import java.nio.file.Path;
import java.sql.Connection;
import java.sql.DriverManager;
import java.sql.ResultSet;
import java.sql.SQLException;
import java.sql.Statement;
import java.util.ArrayList;
import java.util.List;
import java.util.TreeSet;
import java.util.regex.Matcher;
import java.util.regex.Pattern;
import org.flywaydb.core.Flyway;
import org.junit.jupiter.api.Test;
import org.testcontainers.containers.PostgreSQLContainer;

/**
 * 勤怠の DB に外部キー制約がないことと、参照切れを調べる SQL（docs/sql/attendance-check-references.sql）が、
 * 外していった関係を漏れなく調べることを確かめる。
 */
class AttendanceReferencesTest {

    /** 参照切れを調べる SQL のファイル（テストは attendance フォルダーで動く）。 */
    private static final Path CHECK_SQL = Path.of("..", "docs", "sql", "attendance-check-references.sql");

    /** 参照切れを調べる SQL の、1つの関係の見出し。 */
    private static final Pattern BLOCK = Pattern.compile(
            "SELECT '(\\w+)' AS table_name, '(\\w+)' AS column_name, '(\\w+)' AS referenced_table");

    /** 外部キーがあった最後の版（V19 で外した）。 */
    private static final String LAST_VERSION_WITH_FOREIGN_KEYS = "18";

    /**
     * 空の別データベースを作り、指定の版までマイグレーションを適用して、接続の URL を返す。
     *
     * @param name   データベース名
     * @param target 適用する最後の版（latest なら最新まで）
     * @return JDBC の URL
     * @throws SQLException 作成に失敗したとき
     */
    private static String createMigratedDatabase(String name, String target) throws SQLException {
        PostgreSQLContainer<?> pg = PostgresTestConfig.container();
        try (Connection c = DriverManager.getConnection(pg.getJdbcUrl(), pg.getUsername(), pg.getPassword());
             Statement s = c.createStatement()) {
            s.execute("create database " + name);
        }
        String url = pg.getJdbcUrl().replaceFirst("/[^/?]+(\\?|$)", "/" + name + "$1");
        Flyway.configure().dataSource(url, pg.getUsername(), pg.getPassword()).target(target).load().migrate();
        return url;
    }

    /**
     * 外部キー制約を「表.列 -> 参照先の表」の形で全部取り出す。
     *
     * @param url JDBC の URL
     * @return 並べた文字列
     * @throws SQLException 問い合わせに失敗したとき
     */
    private static TreeSet<String> foreignKeys(String url) throws SQLException {
        PostgreSQLContainer<?> pg = PostgresTestConfig.container();
        TreeSet<String> result = new TreeSet<>();
        try (Connection c = DriverManager.getConnection(url, pg.getUsername(), pg.getPassword());
             Statement s = c.createStatement();
             ResultSet rs = s.executeQuery("select c.conrelid::regclass::text as t, a.attname as col, "
                     + "c.confrelid::regclass::text as ref from pg_constraint c "
                     + "join pg_attribute a on a.attrelid = c.conrelid and a.attnum = c.conkey[1] "
                     + "where c.contype = 'f'")) {
            while (rs.next()) {
                result.add(rs.getString("t") + "." + rs.getString("col") + " -> " + rs.getString("ref"));
            }
        }
        return result;
    }

    /**
     * 参照切れを調べる SQL が見ている関係を、「表.列 -> 参照先の表」の形で全部取り出す。
     *
     * @return 並べた文字列
     * @throws Exception ファイルを読めないとき
     */
    private static TreeSet<String> checkedRelations() throws Exception {
        TreeSet<String> result = new TreeSet<>();
        Matcher m = BLOCK.matcher(Files.readString(CHECK_SQL));
        while (m.find()) {
            result.add(m.group(1) + "." + m.group(2) + " -> " + m.group(3));
        }
        return result;
    }

    /** 最新のマイグレーションのあと、データベースに外部キー制約が1つもない。 */
    @Test
    void latestSchemaHasNoForeignKeys() throws Exception {
        String url = createMigratedDatabase("fk_latest", "latest");
        assertThat(foreignKeys(url)).isEmpty();
    }

    /** V18 までにあった外部キーは、1つ残らず、参照切れの SQL の調べる対象に入っている（過不足なし）。 */
    @Test
    void referenceCheckCoversEveryRelationThatHadAForeignKey() throws Exception {
        String url = createMigratedDatabase("fk_probe_v18", LAST_VERSION_WITH_FOREIGN_KEYS);
        TreeSet<String> before = foreignKeys(url);
        assertThat(before).hasSize(43);
        assertThat(checkedRelations()).containsAll(before);
    }

    /** 参照切れの SQL が見ている表と列は、最新のスキーマに実在し、正常なデータでは1行も返らず、壊れたデータは見つける。 */
    @Test
    void referenceCheckReturnsNothingForGoodDataAndFindsBrokenReferences() throws Exception {
        String url = createMigratedDatabase("fk_check_run", "latest");
        PostgreSQLContainer<?> pg = PostgresTestConfig.container();
        String sql = Files.readString(CHECK_SQL);
        try (Connection c = DriverManager.getConnection(url, pg.getUsername(), pg.getPassword());
             Statement s = c.createStatement()) {
            assertThat(rows(s, sql)).isEmpty();

            // 存在しない上長と部署を指す社員（外部キーがないので入る）。
            s.execute("insert into employees (employee_no, name, password_hash, role, work_pattern_id, manager_id, "
                    + "department_id) values ('ORPHAN-1', '参照切れ', 'hash', 'EMPLOYEE', "
                    + "(select min(id) from work_patterns), 987654, 876543)");
            assertThat(rows(s, sql)).containsExactlyInAnyOrder(
                    "employees|manager_id|employees|987654",
                    "employees|department_id|departments|876543");
        }
    }

    /**
     * 参照切れの SQL を実行して、返った行を「表|列|参照先|値」の文字列にする。
     *
     * @param s   文
     * @param sql 参照切れの SQL
     * @return 返った行
     * @throws SQLException 実行に失敗したとき
     */
    private static List<String> rows(Statement s, String sql) throws SQLException {
        List<String> result = new ArrayList<>();
        try (ResultSet rs = s.executeQuery(sql)) {
            while (rs.next()) {
                result.add(rs.getString("table_name") + "|" + rs.getString("column_name") + "|"
                        + rs.getString("referenced_table") + "|" + rs.getLong("missing_value"));
            }
        }
        return result;
    }
}
