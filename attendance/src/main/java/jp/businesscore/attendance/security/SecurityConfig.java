package jp.businesscore.attendance.security;

import org.springframework.beans.factory.annotation.Value;
import org.springframework.context.annotation.Bean;
import org.springframework.context.annotation.Configuration;
import org.springframework.security.config.Customizer;
import org.springframework.security.config.annotation.web.builders.HttpSecurity;
import org.springframework.security.crypto.bcrypt.BCryptPasswordEncoder;
import org.springframework.security.crypto.password.PasswordEncoder;
import org.springframework.security.web.SecurityFilterChain;

/**
 * 認証の設定。社員番号とパスワードのフォームログインで、ログイン画面と静的資源以外はログイン必須。
 */
@Configuration
public class SecurityConfig {

    /**
     * 画面ごとのアクセス制御とログイン・ログアウトの設定を作る。
     *
     * @param http        Spring Security の設定の入口
     * @param demoEnabled デモログインを有効にするか（有効なときだけ {@code /demo-login} を公開する）
     * @return セキュリティフィルタの連なり
     * @throws Exception 設定に失敗したとき
     */
    @Bean
    SecurityFilterChain filterChain(HttpSecurity http,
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
