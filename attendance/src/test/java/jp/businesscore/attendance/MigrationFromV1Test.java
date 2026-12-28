package jp.businesscore.attendance;

import static org.assertj.core.api.Assertions.assertThat;
import static org.assertj.core.api.Assertions.assertThatThrownBy;

import java.sql.Connection;
import java.sql.DriverManager;
import java.sql.ResultSet;
import java.sql.SQLException;
import java.sql.Statement;
import org.flywaydb.core.Flyway;
import org.junit.jupiter.api.Test;
import org.testcontainers.containers.PostgreSQLContainer;

/** J1（V1 だけ適用済み）の DB に、あとのマイグレーションを適用しても、既存の社員が壊れないことを確かめる。 */
class MigrationFromV1Test {

    /**
     * 空の別データベースを作り、接続の URL を返す。
     *
     * @param name データベース名
     * @return JDBC の URL
     * @throws SQLException 作成に失敗したとき
     */
    private static String createDatabase(String name) throws SQLException {
        PostgreSQLContainer<?> pg = PostgresTestConfig.container();
        try (Connection c = DriverManager.getConnection(pg.getJdbcUrl(), pg.getUsername(), pg.getPassword());
             Statement s = c.createStatement()) {
            s.execute("create database " + name);
        }
        return pg.getJdbcUrl().replaceFirst("/[^/?]+(\\?|$)", "/" + name + "$1");
    }

    /**
     * 指定の版まで、マイグレーションを適用する。
     *
     * @param url    JDBC の URL
     * @param target 適用する最後の版（latest なら最新まで）
     */
    private static void migrate(String url, String target) {
        PostgreSQLContainer<?> pg = PostgresTestConfig.container();
        Flyway.configure().dataSource(url, pg.getUsername(), pg.getPassword()).target(target).load().migrate();
    }

    /** V1 で入っていた社員が、V2 のあとも残り、勤務区分「標準」と有効な状態になる。 */
    @Test
    void existingEmployeesGetDefaultPatternWhenUpgradingFromV1() throws Exception {
        String url = createDatabase("migration_from_v1");
        PostgreSQLContainer<?> pg = PostgresTestConfig.container();
        migrate(url, "1");
        try (Connection c = DriverManager.getConnection(url, pg.getUsername(), pg.getPassword());
             Statement s = c.createStatement()) {
            s.execute("insert into employees (employee_no, name, password_hash, role) "
                    + "values ('OLD-1', '旧社員', 'hash', 'ADMIN')");

            migrate(url, "latest");

            try (ResultSet rs = s.executeQuery("select e.active, e.version, e.manager_id, p.name "
                    + "from employees e join work_patterns p on p.id = e.work_pattern_id where e.employee_no = 'OLD-1'")) {
                assertThat(rs.next()).isTrue();
                assertThat(rs.getBoolean("active")).isTrue();
                assertThat(rs.getLong("version")).isZero();
                assertThat(rs.getObject("manager_id")).isNull();
                assertThat(rs.getString("name")).isEqualTo("標準");
            }
        }
    }

    /** V4 の制約で、不正な曜日の値は DB に入らない。 */
    @Test
    void dayColumnsRejectInvalidValues() throws Exception {
        String url = createDatabase("migration_checks");
        PostgreSQLContainer<?> pg = PostgresTestConfig.container();
        migrate(url, "latest");
        try (Connection c = DriverManager.getConnection(url, pg.getUsername(), pg.getPassword());
             Statement s = c.createStatement()) {
            assertThatThrownBy(() -> s.execute("insert into work_patterns (name, start_time, end_time, legal_holiday_day) "
                    + "values ('x', '09:00', '18:00', 'FUNDAY')")).isInstanceOf(SQLException.class);
            assertThatThrownBy(() -> s.execute("insert into work_patterns (name, start_time, end_time, scheduled_off_days) "
                    + "values ('y', '09:00', '18:00', 'SATURDAY,SUNDA')")).isInstanceOf(SQLException.class);
            s.execute("insert into work_patterns (name, start_time, end_time, scheduled_off_days) "
                    + "values ('z', '09:00', '18:00', 'SATURDAY,SUNDAY')");
            s.execute("insert into work_patterns (name, start_time, end_time, scheduled_off_days) "
                    + "values ('w', '09:00', '18:00', '')");
        }
    }

    /** V11 までに作られた申請の行は、V12（休暇の列・制約）を適用しても変わらず、休暇の列は空のまま残る。 */
    @Test
    void existingRequestsSurviveLeaveMigration() throws Exception {
        String url = createDatabase("migration_v11_to_v12");
        PostgreSQLContainer<?> pg = PostgresTestConfig.container();
        migrate(url, "11");
        try (Connection c = DriverManager.getConnection(url, pg.getUsername(), pg.getPassword());
             Statement s = c.createStatement()) {
            s.execute("insert into employees (employee_no, name, password_hash, role, work_pattern_id) "
                    + "select 'OLD-2', '旧社員2', 'hash', 'ADMIN', id from work_patterns limit 1");
            s.execute("insert into requests (type, employee_id, status, current_step, reason, proposed_clock_in, "
                    + "proposed_clock_out, created_at) select 'PUNCH_CORRECTION', id, 'PENDING', 1, '申請中', "
                    + "'2026-12-01T00:00:00Z', '2026-12-01T09:00:00Z', now() from employees where employee_no = 'OLD-2'");
            for (String status : new String[] {"APPROVED", "REJECTED", "WITHDRAWN"}) {
                s.execute("insert into requests (type, employee_id, status, reason, proposed_clock_in, "
                        + "proposed_clock_out, created_at) select 'PUNCH_CORRECTION', id, '" + status + "', '" + status
                        + "', '2026-12-02T00:00:00Z', '2026-12-02T09:00:00Z', now() from employees "
                        + "where employee_no = 'OLD-2'");
            }

            migrate(url, "latest");

            try (ResultSet rs = s.executeQuery("select count(*) as n, count(leave_kind) as kinds, "
                    + "count(leave_period) as periods, count(cancelled_by_id) as cancelled, "
                    + "count(*) filter (where type = 'PUNCH_CORRECTION') as corrections from requests")) {
                assertThat(rs.next()).isTrue();
                assertThat(rs.getInt("n")).isEqualTo(4);
                assertThat(rs.getInt("kinds")).isZero();
                assertThat(rs.getInt("periods")).isZero();
                assertThat(rs.getInt("cancelled")).isZero();
                assertThat(rs.getInt("corrections")).isEqualTo(4);
            }
        }
    }

    /**
     * 申請の表の、V12 までにある列の値の要約（行の並びと値が変わっていないことの確認に使う）。
     *
     * @param s 文
     * @return 要約
     * @throws SQLException 問い合わせに失敗したとき
     */
    private static String digest(Statement s) throws SQLException {
        try (ResultSet rs = s.executeQuery("select md5(string_agg(concat_ws('|', id, type, employee_id, status, "
                + "current_step, reason, leave_kind, leave_unit, leave_start, leave_end, leave_days, "
                + "target_request_id, cancelled_by_id, created_at), ',' order by id)) from requests")) {
            rs.next();
            return rs.getString(1);
        }
    }

    /** V12 までに作られた申請（打刻の修正・休暇・取り消された休暇）の行は、V13 を適用しても変わらない。 */
    @Test
    void existingLeaveRequestsSurviveOvertimeMigration() throws Exception {
        String url = createDatabase("migration_v12_to_v13");
        PostgreSQLContainer<?> pg = PostgresTestConfig.container();
        migrate(url, "12");
        try (Connection c = DriverManager.getConnection(url, pg.getUsername(), pg.getPassword());
             Statement s = c.createStatement()) {
            s.execute("insert into employees (employee_no, name, password_hash, role, work_pattern_id) "
                    + "select 'OLD-3', '旧社員3', 'hash', 'ADMIN', id from work_patterns limit 1");
            s.execute("insert into requests (type, employee_id, status, reason, proposed_clock_in, proposed_clock_out, "
                    + "created_at) select 'PUNCH_CORRECTION', id, 'APPROVED', 'x', '2026-12-02T00:00:00Z', "
                    + "'2026-12-02T09:00:00Z', now() from employees where employee_no = 'OLD-3'");
            s.execute("insert into requests (type, employee_id, status, reason, leave_kind, leave_unit, leave_start, "
                    + "leave_end, leave_days, created_at) select 'LEAVE', id, 'APPROVED', 'x', 'PAID', 'FULL', "
                    + "'2027-01-04', '2027-01-04', 1, now() from employees where employee_no = 'OLD-3'");
            s.execute("insert into requests (type, employee_id, status, reason, target_request_id, created_at) "
                    + "select 'LEAVE_CANCEL', e.id, 'APPROVED', 'x', r.id, now() from employees e, requests r "
                    + "where e.employee_no = 'OLD-3' and r.type = 'LEAVE'");
            s.execute("update requests set cancelled_by_id = (select id from requests where type = 'LEAVE_CANCEL') "
                    + "where type = 'LEAVE'");
            // 申請中の休暇（申請中の行は、現在の段を持つ）
            s.execute("insert into requests (type, employee_id, status, current_step, reason, leave_kind, leave_unit, "
                    + "leave_start, leave_end, leave_days, created_at) select 'LEAVE', id, 'PENDING', 1, 'p', "
                    + "'SPECIAL', 'AM', '2027-02-01', '2027-02-01', 0.5, now() from employees "
                    + "where employee_no = 'OLD-3'");
            String before = digest(s);

            migrate(url, "latest");

            // 既存の行は、列の値まで変わらない
            assertThat(digest(s)).isEqualTo(before);
            try (ResultSet rs = s.executeQuery("select count(*) as n, count(overtime_kind) as kinds, "
                    + "count(overtime_period) as periods, count(cancelled_by_id) as cancelled from requests")) {
                assertThat(rs.next()).isTrue();
                assertThat(rs.getInt("n")).isEqualTo(4);
                assertThat(rs.getInt("kinds")).isZero();
                assertThat(rs.getInt("periods")).isZero();
                assertThat(rs.getInt("cancelled")).isEqualTo(1);
            }
        }
    }
    /** V13 までに作られた社員・申請の行は、V14（入社日・付与の表）を適用しても変わらず、入社日は空のまま、付与の表は空で使える。 */
    @Test
    void existingRowsSurvivePaidLeaveMigration() throws Exception {
        String url = createDatabase("migration_v13_to_v14");
        PostgreSQLContainer<?> pg = PostgresTestConfig.container();
        migrate(url, "13");
        try (Connection c = DriverManager.getConnection(url, pg.getUsername(), pg.getPassword());
             Statement s = c.createStatement()) {
            s.execute("insert into employees (employee_no, name, password_hash, role, work_pattern_id) "
                    + "select 'OLD-4', '旧社員4', 'hash', 'ADMIN', id from work_patterns limit 1");
            s.execute("insert into requests (type, employee_id, status, reason, leave_kind, leave_unit, leave_start, "
                    + "leave_end, leave_days, created_at) select 'LEAVE', id, 'APPROVED', 'x', 'PAID', 'FULL', "
                    + "'2027-01-04', '2027-01-04', 1, now() from employees where employee_no = 'OLD-4'");
            String employeeBefore = employeeDigest(s);
            String requestsBefore = digest(s);

            migrate(url, "latest");

            assertThat(employeeDigest(s)).isEqualTo(employeeBefore);
            assertThat(digest(s)).isEqualTo(requestsBefore);
            try (ResultSet rs = s.executeQuery("select hired_on from employees where employee_no = 'OLD-4'")) {
                assertThat(rs.next()).isTrue();
                assertThat(rs.getObject("hired_on")).isNull();
            }
            try (ResultSet rs = s.executeQuery("select count(*) as n from paid_leave_grants")) {
                assertThat(rs.next()).isTrue();
                assertThat(rs.getInt("n")).isZero();
            }
            // 既存の社員に、付与を入れられる
            s.execute("insert into paid_leave_grants (employee_id, granted_on, days, kind, service_months, created_by_id, "
                    + "created_at) select id, '2026-10-01', 10, 'AUTO', 6, id, now() from employees where employee_no = 'OLD-4'");
        }
    }

    /**
     * V17 から最新へ移すと、給与の設定の表ができ、初期値（月平均所定労働時間160・サンプルの区間表）が入る。
     * 給与の設定は1行だけで、2行目は入らない。
     */
    @Test
    void payrollTablesAreCreatedWithDefaults() throws Exception {
        String url = createDatabase("migration_v17_to_v18");
        PostgreSQLContainer<?> pg = PostgresTestConfig.container();
        migrate(url, "17");
        migrate(url, "latest");
        try (Connection c = DriverManager.getConnection(url, pg.getUsername(), pg.getPassword());
             Statement s = c.createStatement()) {
            try (ResultSet rs = s.executeQuery("select avg_monthly_hours, compensatory_paid from payroll_settings")) {
                assertThat(rs.next()).isTrue();
                assertThat(rs.getBigDecimal(1)).isEqualByComparingTo("160");
                assertThat(rs.getBoolean(2)).isTrue();
                assertThat(rs.next()).isFalse();
            }
            try (ResultSet rs = s.executeQuery("select count(*), min(lower_bound) from payroll_tax_brackets")) {
                assertThat(rs.next()).isTrue();
                assertThat(rs.getInt(1)).isPositive();
                assertThat(rs.getInt(2)).isZero();
            }
            assertThatThrownBy(() -> s.execute("insert into payroll_settings (id, avg_monthly_hours, updated_at) values (2, 160, now())"))
                    .isInstanceOf(SQLException.class).hasMessageContaining("payroll_settings_id_check");
            // 月の締めの確定値には、給与の計算に使う列が足され、V18 より前の行は NULL のまま
            try (ResultSet rs = s.executeQuery("select count(*) from information_schema.columns where table_name = "
                    + "'month_closing_totals' and column_name in ('shifted_scheduled', 'scheduled_days', "
                    + "'absence_days', 'compensatory_days')")) {
                assertThat(rs.next()).isTrue();
                assertThat(rs.getInt(1)).isEqualTo(4);
            }
        }
    }

    /**
     * V16 までに作られた代休（ひもづけなし）は、V17 を適用しても変わらず残る。期限の設定は初期値3で、範囲外は入らない。
     * ひもづけは、代休だけが持て、自分自身は指せない。
     */
    @Test
    void existingCompensatoryLeavesSurviveLinkMigration() throws Exception {
        String url = createDatabase("migration_v16_to_v17");
        PostgreSQLContainer<?> pg = PostgresTestConfig.container();
        migrate(url, "16");
        try (Connection c = DriverManager.getConnection(url, pg.getUsername(), pg.getPassword());
             Statement s = c.createStatement()) {
            s.execute("insert into employees (employee_no, name, password_hash, role, work_pattern_id) "
                    + "select 'OLD-5', '旧社員5', 'hash', 'ADMIN', id from work_patterns limit 1");
            s.execute("insert into requests (type, employee_id, status, reason, leave_kind, leave_unit, leave_start, "
                    + "leave_end, leave_days, created_at) select 'LEAVE', id, 'APPROVED', 'x', 'COMPENSATORY', 'FULL', "
                    + "'2027-01-04', '2027-01-04', 1, now() from employees where employee_no = 'OLD-5'");
            String before = digest(s);

            migrate(url, "latest");

            assertThat(digest(s)).isEqualTo(before);
            try (ResultSet rs = s.executeQuery("select compensates_request_id from requests")) {
                assertThat(rs.next()).isTrue();
                assertThat(rs.getObject(1)).isNull();
            }
            try (ResultSet rs = s.executeQuery("select compensatory_deadline_months from labor_agreement_settings")) {
                assertThat(rs.next()).isTrue();
                assertThat(rs.getInt(1)).isEqualTo(3);
            }
            assertThatThrownBy(() -> s.execute("update labor_agreement_settings set compensatory_deadline_months = 13"))
                    .isInstanceOf(SQLException.class);
            assertThatThrownBy(() -> s.execute("update labor_agreement_settings set compensatory_deadline_months = -1"))
                    .isInstanceOf(SQLException.class);
            s.execute("update labor_agreement_settings set compensatory_deadline_months = 0");
            // 代休は、休日労働（ここでは別の行）を指せる。代休以外と自分自身は指せない
            s.execute("insert into requests (type, employee_id, status, reason, created_at, overtime_kind, overtime_date, "
                    + "overtime_start, overtime_end, overtime_minutes, overtime_timing) select 'OVERTIME', id, 'APPROVED', "
                    + "'w', now(), 'HOLIDAY', '2027-01-02', '2027-01-02T01:00:00Z', '2027-01-02T04:00:00Z', 180, 'AFTER' "
                    + "from employees where employee_no = 'OLD-5'");
            s.execute("update requests set compensates_request_id = (select id from requests where type = 'OVERTIME') "
                    + "where type = 'LEAVE'");
            assertThatThrownBy(() -> s.execute("update requests set compensates_request_id = id where type = 'LEAVE'"))
                    .isInstanceOf(SQLException.class);
            assertThatThrownBy(() -> s.execute("update requests set compensates_request_id = "
                    + "(select id from requests where type = 'LEAVE') where type = 'OVERTIME'"))
                    .isInstanceOf(SQLException.class);
            assertThatThrownBy(() -> s.execute("update requests set leave_kind = 'PAID' where type = 'LEAVE'"))
                    .isInstanceOf(SQLException.class);
        }
    }

    /**
     * 社員の表の、V14 より前からある列の値の要約（行の並びと値が変わっていないことの確認に使う）。
     *
     * @param s 文
     * @return 要約
     * @throws SQLException 読み込みに失敗したとき
     */
    private static String employeeDigest(Statement s) throws SQLException {
        StringBuilder sb = new StringBuilder();
        try (ResultSet rs = s.executeQuery("select id, employee_no, name, password_hash, role, work_pattern_id, "
                + "manager_id, department_id, active, version from employees order by id")) {
            while (rs.next()) {
                for (int i = 1; i <= 10; i++) {
                    sb.append(rs.getString(i)).append('|');
                }
                sb.append('\n');
            }
        }
        return sb.toString();
    }

    /** V14 までの DB に V15 を適用しても社員の行は変わらず、36協定の設定が初期値の1行だけできる。2行目と範囲外の値は入らない。 */
    @Test
    void laborAgreementSettingsAreSeededAndConstrained() throws Exception {
        String url = createDatabase("migration_v14_to_v15");
        PostgreSQLContainer<?> pg = PostgresTestConfig.container();
        migrate(url, "14");
        try (Connection c = DriverManager.getConnection(url, pg.getUsername(), pg.getPassword());
             Statement s = c.createStatement()) {
            s.execute("insert into employees (employee_no, name, password_hash, role, work_pattern_id) "
                    + "select 'OLD-3', '旧社員3', 'hash', 'ADMIN', id from work_patterns limit 1");

            migrate(url, "latest");

            try (ResultSet rs = s.executeQuery("select id, has_special_clause, year_start_month, version, updated_by_id "
                    + "from labor_agreement_settings")) {
                assertThat(rs.next()).isTrue();
                assertThat(rs.getInt("id")).isEqualTo(1);
                assertThat(rs.getBoolean("has_special_clause")).isFalse();
                assertThat(rs.getInt("year_start_month")).isEqualTo(1);
                assertThat(rs.getLong("version")).isZero();
                assertThat(rs.getObject("updated_by_id")).isNull();
                assertThat(rs.next()).isFalse();
            }
            try (ResultSet rs = s.executeQuery("select count(*) as n from employees where employee_no = 'OLD-3'")) {
                assertThat(rs.next()).isTrue();
                assertThat(rs.getInt("n")).isEqualTo(1);
            }
            assertThatThrownBy(() -> s.execute("insert into labor_agreement_settings (id, updated_at) values (2, now())"))
                    .isInstanceOf(SQLException.class);
            assertThatThrownBy(() -> s.execute("update labor_agreement_settings set year_start_month = 13"))
                    .isInstanceOf(SQLException.class);
            assertThatThrownBy(() -> s.execute("update labor_agreement_settings set year_start_month = 0"))
                    .isInstanceOf(SQLException.class);
            try (ResultSet rs = s.executeQuery("select day_boundary::text as b from labor_agreement_settings")) {
                assertThat(rs.next()).isTrue();
                assertThat(rs.getString("b")).isEqualTo("05:00:00");
            }
            s.execute("update labor_agreement_settings set day_boundary = '12:00'");
            s.execute("update labor_agreement_settings set day_boundary = '00:00'");
            assertThatThrownBy(() -> s.execute("update labor_agreement_settings set day_boundary = '12:01'"))
                    .isInstanceOf(SQLException.class);
            assertThatThrownBy(() -> s.execute("update labor_agreement_settings set day_boundary = '05:00:30'"))
                    .isInstanceOf(SQLException.class);
        }
    }

    /** V15 までの DB に V16 を適用しても社員の行は変わらず、締めの表は空で使える。再開されていない締めは月ごとに1つ、再開の3列はそろって入る。 */
    @Test
    void monthClosingsAreEmptyAndConstrained() throws Exception {
        String url = createDatabase("migration_v15_to_v16");
        PostgreSQLContainer<?> pg = PostgresTestConfig.container();
        migrate(url, "15");
        try (Connection c = DriverManager.getConnection(url, pg.getUsername(), pg.getPassword());
             Statement s = c.createStatement()) {
            s.execute("insert into employees (employee_no, name, password_hash, role, work_pattern_id) "
                    + "select 'OLD-4', '旧社員4', 'hash', 'ADMIN', id from work_patterns limit 1");

            migrate(url, "latest");

            try (ResultSet rs = s.executeQuery("select count(*) as n from employees where employee_no = 'OLD-4'")) {
                assertThat(rs.next()).isTrue();
                assertThat(rs.getInt("n")).isEqualTo(1);
            }
            try (ResultSet rs = s.executeQuery("select (select count(*) from month_closings) as a, "
                    + "(select count(*) from month_closing_totals) as b")) {
                assertThat(rs.next()).isTrue();
                assertThat(rs.getInt("a")).isZero();
                assertThat(rs.getInt("b")).isZero();
            }
            s.execute("insert into month_closings (month, closed_at, closed_by_id) "
                    + "select '2030-01-01', now(), id from employees where employee_no = 'OLD-4'");
            assertThatThrownBy(() -> s.execute("insert into month_closings (month, closed_at, closed_by_id) "
                    + "select '2030-01-01', now(), id from employees where employee_no = 'OLD-4'"))
                    .as("再開されていない締めは、月ごとに1つ").isInstanceOf(SQLException.class);
            assertThatThrownBy(() -> s.execute("insert into month_closings (month, closed_at, closed_by_id) "
                    + "select '2030-02-15', now(), id from employees where employee_no = 'OLD-4'"))
                    .as("月は1日").isInstanceOf(SQLException.class);
            assertThatThrownBy(() -> s.execute("update month_closings set reopened_at = now()"))
                    .as("再開の3列は、そろって入る").isInstanceOf(SQLException.class);
            s.execute("update month_closings set reopened_at = now(), reopen_reason = '訂正', "
                    + "reopened_by_id = closed_by_id");
            s.execute("insert into month_closings (month, closed_at, closed_by_id) "
                    + "select '2030-01-01', now(), id from employees where employee_no = 'OLD-4'");
            // 修正の履歴：申請によるものに加えて、管理者が直したもの（直した人と理由つき）も入る。どちらもないものは入らない
            s.execute("insert into work_sessions (employee_id, work_date, clock_in, clock_out) "
                    + "select id, '2030-01-02', '2030-01-02 09:00+09', '2030-01-02 18:00+09' "
                    + "from employees where employee_no = 'OLD-4'");
            assertThatThrownBy(() -> s.execute("insert into work_session_revisions (session_id, after_clock_in, "
                    + "after_clock_out, revised_at) select id, clock_in, clock_out, now() from work_sessions"))
                    .as("申請も管理者もない履歴は入らない").isInstanceOf(SQLException.class);
            s.execute("insert into work_session_revisions (session_id, revised_by_id, reason, after_clock_in, "
                    + "after_clock_out, revised_at) select ws.id, e.id, '退職', ws.clock_in, ws.clock_out, now() "
                    + "from work_sessions ws join employees e on e.id = ws.employee_id");
        }
    }
}
