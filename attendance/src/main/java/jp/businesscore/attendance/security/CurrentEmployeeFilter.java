package jp.businesscore.attendance.security;

import jakarta.servlet.FilterChain;
import jakarta.servlet.ServletException;
import jakarta.servlet.http.HttpServletRequest;
import jakarta.servlet.http.HttpServletResponse;
import java.io.IOException;
import java.util.Optional;
import jp.businesscore.attendance.employee.Employee;
import jp.businesscore.attendance.employee.EmployeeRepository;
import org.springframework.security.authentication.AnonymousAuthenticationToken;
import org.springframework.security.core.Authentication;
import org.springframework.security.core.GrantedAuthority;
import org.springframework.security.core.context.SecurityContextHolder;
import org.springframework.web.filter.OncePerRequestFilter;

/**
 * ログイン中の社員が、いまも有効で、ログイン時と同じロールかを、リクエストのたびにデータベースで確かめる。
 *
 * <p>ロールや有効・無効の変更が、すでに開いているセッションにも直ちに効くようにするため。
 * 無効にされた社員、ロールを変えられた社員は、セッションを破棄してログイン画面へ戻す
 * （管理者が無効・降格された後に、開いたままの画面から自分を元に戻すのを防ぐ）。
 * 1リクエストにつき主キー索引の問い合わせが1回増える。
 */
public class CurrentEmployeeFilter extends OncePerRequestFilter {

    /** 社員のリポジトリ。 */
    private final EmployeeRepository employees;

    /**
     * フィルターを作る。
     *
     * @param employees 社員のリポジトリ
     */
    public CurrentEmployeeFilter(EmployeeRepository employees) {
        this.employees = employees;
    }

    /**
     * ログイン済みのときだけ、社員の状態を確かめる。
     *
     * @param request     リクエスト
     * @param response    レスポンス
     * @param filterChain 次のフィルター
     * @throws ServletException 後続の処理の例外
     * @throws IOException      入出力の例外
     */
    @Override
    protected void doFilterInternal(HttpServletRequest request, HttpServletResponse response,
                                    FilterChain filterChain) throws ServletException, IOException {
        Authentication auth = SecurityContextHolder.getContext().getAuthentication();
        if (auth != null && auth.isAuthenticated() && !(auth instanceof AnonymousAuthenticationToken)
                && !stillValid(auth)) {
            SecurityContextHolder.clearContext();
            if (request.getSession(false) != null) {
                request.getSession(false).invalidate();
            }
            response.sendRedirect(request.getContextPath() + "/login");
            return;
        }
        filterChain.doFilter(request, response);
    }

    /**
     * 社員がいまも有効で、ログイン時と同じロールかを返す。
     *
     * @param auth ログイン中の認証
     * @return 有効で、ロールが同じなら true
     */
    private boolean stillValid(Authentication auth) {
        Optional<Employee> current = employees.findByEmployeeNo(auth.getName());
        return current.isPresent() && current.get().isActive()
                && auth.getAuthorities().stream().map(GrantedAuthority::getAuthority)
                        .anyMatch(a -> a.equals(current.get().getRole().authority()));
    }
}
