package jp.businesscore.attendance.security;

import jp.businesscore.attendance.employee.EmployeeRepository;
import org.springframework.beans.factory.annotation.Value;
import org.springframework.context.annotation.Bean;
import org.springframework.context.annotation.Configuration;
import org.springframework.security.config.Customizer;
import org.springframework.security.config.annotation.web.builders.HttpSecurity;
import org.springframework.security.crypto.bcrypt.BCryptPasswordEncoder;
import org.springframework.security.crypto.password.PasswordEncoder;
import org.springframework.security.web.SecurityFilterChain;
import org.springframework.security.web.authentication.AnonymousAuthenticationFilter;

/**
 * 認証の設定。社員番号とパスワードのフォームログインで、ログイン画面と静的資源以外はログイン必須。
 */
@Configuration
public class SecurityConfig {

    /**
     * 画面ごとのアクセス制御とログイン・ログアウトの設定を作る。
     *
     * @param http        Spring Security の設定の入口
     * @param employees   社員のリポジトリ（ログイン中の社員の状態の確認に使う）
     * @param demoEnabled デモログインを有効にするか（有効なときだけ {@code /demo-login} を公開する）
     * @return セキュリティフィルタの連なり
     * @throws Exception 設定に失敗したとき
     */
    @Bean
    SecurityFilterChain filterChain(HttpSecurity http, EmployeeRepository employees,
                                    @Value("${attendance.demo.enabled:false}") boolean demoEnabled)
            throws Exception {
        http
                .authorizeHttpRequests(auth -> {
                    auth.requestMatchers("/login", "/css/**", "/webjars/**", "/error").permitAll();
                    if (demoEnabled) {
                        auth.requestMatchers("/demo-login").permitAll();
                    }
                    // マスタの画面は管理者だけ（URL の段階で止める）
                    auth.requestMatchers("/masters/**").hasRole("ADMIN");
                    // 承認の画面は承認者と管理者だけ（承認できる申請かどうかは、サービスが申請ごとに判定する）
                    auth.requestMatchers("/approvals/**").hasAnyRole("APPROVER", "ADMIN");
                    // 代理人の登録も、承認者と管理者だけ
                    auth.requestMatchers("/delegations/**").hasAnyRole("APPROVER", "ADMIN");
                    auth.anyRequest().authenticated();
                })
                .formLogin(form -> form
                        .loginPage("/login")
                        .usernameParameter("employeeNo")
                        .defaultSuccessUrl("/", true)
                        .permitAll())
                .logout(logout -> logout
                        .logoutSuccessUrl("/login?logout")
                        .permitAll())
                // ログイン中の社員の有効・ロールを毎回確かめる（認可の前に実行する）
                .addFilterAfter(new CurrentEmployeeFilter(employees), AnonymousAuthenticationFilter.class)
                .csrf(Customizer.withDefaults());
        return http.build();
    }

    /**
     * パスワードのハッシュ化に使うエンコーダー（BCrypt）。
     *
     * @return パスワードエンコーダー
     */
    @Bean
    PasswordEncoder passwordEncoder() {
        return new BCryptPasswordEncoder();
    }
}
