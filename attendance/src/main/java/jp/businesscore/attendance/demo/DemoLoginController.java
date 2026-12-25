package jp.businesscore.attendance.demo;

import jakarta.servlet.http.HttpServletRequest;
import jakarta.servlet.http.HttpServletResponse;
import jp.businesscore.attendance.employee.Employee;
import jp.businesscore.attendance.employee.EmployeeRepository;
import org.springframework.boot.autoconfigure.condition.ConditionalOnBooleanProperty;
import org.springframework.http.HttpStatus;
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

/**
 * 「デモユーザーでログイン」。デモ社員の社員番号を指定すると、パスワードなしでログインする。
 *
 * <p>{@code attendance.demo.enabled=true} のときだけ存在する（無効のときはログイン必須の扱いで、入れない）。
 * 指定できるのは {@link DemoUserInitializer#DEMO_USERS} の社員だけで、DB の氏名とロールも定義と一致している必要がある
 * （同じ社員番号の本物の社員になりすませない）。
 */
@Controller
@ConditionalOnBooleanProperty("attendance.demo.enabled")
public class DemoLoginController {

    /** 社員番号からユーザーを読み込むサービス。 */
    private final UserDetailsService userDetailsService;

    /** 社員のリポジトリ（デモ社員かどうかの確認に使う）。 */
    private final EmployeeRepository employees;

    /** 認証をセッションに保存する部品。 */
    private final HttpSessionSecurityContextRepository contextRepository =
            new HttpSessionSecurityContextRepository();

    /**
     * コントローラーを作る。
     *
     * @param userDetailsService 社員番号からユーザーを読み込むサービス
     * @param employees          社員のリポジトリ
     */
    public DemoLoginController(UserDetailsService userDetailsService, EmployeeRepository employees) {
        this.userDetailsService = userDetailsService;
        this.employees = employees;
    }

    /**
     * デモ社員としてログインし、ホームへ移る。ログイン前のセッション ID は捨てて、新しい ID にする。
     *
     * @param employeeNo デモ社員の社員番号
     * @param request    リクエスト（セッションに認証を保存する）
     * @param response   レスポンス
     * @return ホームへのリダイレクト
     */
    @PostMapping("/demo-login")
    public String login(@RequestParam String employeeNo, HttpServletRequest request,
                        HttpServletResponse response) {
        if (!isDemoEmployee(employeeNo)) {
            throw new ResponseStatusException(HttpStatus.BAD_REQUEST, "デモ社員ではありません");
        }
        UserDetails user = userDetailsService.loadUserByUsername(employeeNo);
        if (!user.isEnabled()) {
            throw new ResponseStatusException(HttpStatus.BAD_REQUEST, "無効な社員です");
        }
        // セッション固定化の対策：ログイン前のセッションがあれば、ID を変える（通常のログインと同じ）
        if (request.getSession(false) != null) {
            request.changeSessionId();
        }
        SecurityContext context = SecurityContextHolder.getContextHolderStrategy().createEmptyContext();
        context.setAuthentication(UsernamePasswordAuthenticationToken.authenticated(
                user, null, user.getAuthorities()));
        SecurityContextHolder.getContextHolderStrategy().setContext(context);
        contextRepository.saveContext(context, request, response);
        return "redirect:/";
    }

    /**
     * 定義済みのデモ社員で、DB の氏名とロールも定義と一致するかを返す。
     *
     * @param employeeNo 社員番号
     * @return デモ社員なら true
     */
    private boolean isDemoEmployee(String employeeNo) {
        return DemoUserInitializer.DEMO_USERS.stream()
                .filter(d -> d.employeeNo().equals(employeeNo))
                .anyMatch(d -> employees.findByEmployeeNo(employeeNo)
                        .map((Employee e) -> e.getName().equals(d.name()) && e.getRole() == d.role())
                        .orElse(false));
    }
}
