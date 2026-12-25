package jp.businesscore.attendance.demo;

import jakarta.servlet.http.HttpServletRequest;
import jakarta.servlet.http.HttpServletResponse;
import org.springframework.boot.autoconfigure.condition.ConditionalOnProperty;
import org.springframework.security.authentication.UsernamePasswordAuthenticationToken;
import org.springframework.security.core.context.SecurityContext;
import org.springframework.security.core.context.SecurityContextHolder;
import org.springframework.security.core.userdetails.UserDetails;
import org.springframework.security.core.userdetails.UserDetailsService;
import org.springframework.security.web.context.HttpSessionSecurityContextRepository;
import org.springframework.stereotype.Controller;
import org.springframework.web.bind.annotation.PostMapping;
import org.springframework.web.bind.annotation.RequestParam;
import org.springframework.web.server.ResponseStatusException;
import org.springframework.http.HttpStatus;

/**
 * 「デモユーザーでログイン」。デモ社員の社員番号を指定すると、パスワードなしでログインする。
 *
 * <p>{@code attendance.demo.enabled=true} のときだけ存在する（無効のときは 404）。
 * 指定できるのは {@link DemoUserInitializer#DEMO_USERS} の社員だけ。
 */
@Controller
@ConditionalOnProperty(name = "attendance.demo.enabled", havingValue = "true")
public class DemoLoginController {

    private final UserDetailsService userDetailsService;
    private final HttpSessionSecurityContextRepository contextRepository =
            new HttpSessionSecurityContextRepository();

    /**
     * コントローラーを作る。
     *
     * @param userDetailsService 社員番号からユーザーを読み込むサービス
     */
    public DemoLoginController(UserDetailsService userDetailsService) {
        this.userDetailsService = userDetailsService;
    }

    /**
     * デモ社員としてログインし、ホームへ移る。
     *
     * @param employeeNo デモ社員の社員番号
     * @param request    リクエスト（セッションに認証を保存する）
     * @param response   レスポンス
     * @return ホームへのリダイレクト
     */
    @PostMapping("/demo-login")
    public String login(@RequestParam String employeeNo, HttpServletRequest request,
                        HttpServletResponse response) {
        boolean isDemo = DemoUserInitializer.DEMO_USERS.stream()
                .anyMatch(d -> d.employeeNo().equals(employeeNo));
        if (!isDemo) {
            throw new ResponseStatusException(HttpStatus.BAD_REQUEST, "デモ社員ではありません");
        }
        UserDetails user = userDetailsService.loadUserByUsername(employeeNo);
        SecurityContext context = SecurityContextHolder.createEmptyContext();
        context.setAuthentication(UsernamePasswordAuthenticationToken.authenticated(
                user, null, user.getAuthorities()));
        SecurityContextHolder.setContext(context);
        contextRepository.saveContext(context, request, response);
        return "redirect:/";
    }
}
