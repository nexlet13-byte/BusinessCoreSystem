package jp.businesscore.attendance.employee;

import org.springframework.security.core.authority.SimpleGrantedAuthority;
import org.springframework.security.core.userdetails.User;
import org.springframework.security.core.userdetails.UserDetails;
import org.springframework.security.core.userdetails.UserDetailsService;
import org.springframework.security.core.userdetails.UsernameNotFoundException;
import org.springframework.stereotype.Service;

/** ログイン時に、社員番号から社員を探して Spring Security のユーザーにする。無効な社員はログインできない。 */
@Service
public class EmployeeUserDetailsService implements UserDetailsService {

    /** 社員のリポジトリ。 */
    private final EmployeeRepository employees;

    /**
     * サービスを作る。
     *
     * @param employees 社員のリポジトリ
     */
    public EmployeeUserDetailsService(EmployeeRepository employees) {
        this.employees = employees;
    }

    /**
     * 社員番号でユーザーを読み込む。
     *
     * @param employeeNo 社員番号（ログイン画面の ID）
     * @return ユーザー（ユーザー名は社員番号、権限は {@code ROLE_} ＋ロール名。無効な社員は disabled）
     * @throws UsernameNotFoundException 該当する社員がいないとき
     */
    @Override
    public UserDetails loadUserByUsername(String employeeNo) throws UsernameNotFoundException {
        Employee e = employees.findByEmployeeNo(employeeNo)
                .orElseThrow(() -> new UsernameNotFoundException("社員番号が見つかりません"));
        return User.withUsername(e.getEmployeeNo())
                .password(e.getPasswordHash())
                .authorities(new SimpleGrantedAuthority(e.getRole().authority()))
                .disabled(!e.isActive())
                .build();
    }
}
