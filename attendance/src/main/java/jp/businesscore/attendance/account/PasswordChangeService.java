package jp.businesscore.attendance.account;

import jp.businesscore.attendance.common.BusinessRuleException;
import jp.businesscore.attendance.common.NotFoundException;
import jp.businesscore.attendance.employee.Employee;
import jp.businesscore.attendance.employee.EmployeeRepository;
import jp.businesscore.attendance.employee.EmployeeService;
import org.springframework.security.crypto.password.PasswordEncoder;
import org.springframework.stereotype.Service;
import org.springframework.transaction.annotation.Transactional;

/** 本人によるパスワードの変更（現在のパスワードを確かめてから変える）。 */
@Service
@Transactional
public class PasswordChangeService {

    /** 社員のリポジトリ。 */
    private final EmployeeRepository employees;

    /** パスワードのエンコーダー。 */
    private final PasswordEncoder passwordEncoder;

    /**
     * サービスを作る。
     *
     * @param employees       社員のリポジトリ
     * @param passwordEncoder パスワードのエンコーダー
     */
    public PasswordChangeService(EmployeeRepository employees, PasswordEncoder passwordEncoder) {
        this.employees = employees;
        this.passwordEncoder = passwordEncoder;
    }

    /**
     * パスワードを変更する。
     *
     * @param employeeNo      変更する本人の社員番号
     * @param currentPassword 現在のパスワード（平文）
     * @param newPassword     新しいパスワード（平文）
     * @throws BusinessRuleException 現在のパスワードが違うとき、新しいパスワードが規則に反するとき、現在と同じとき
     * @throws NotFoundException     社員が見つからないとき
     */
    public void change(String employeeNo, String currentPassword, String newPassword) {
        Employee e = employees.findByEmployeeNo(employeeNo)
                .orElseThrow(() -> new NotFoundException("社員 " + employeeNo));
        if (currentPassword == null || !passwordEncoder.matches(currentPassword, e.getPasswordHash())) {
            throw new BusinessRuleException("現在のパスワードが違います。");
        }
        EmployeeService.validatePassword(newPassword);
        if (newPassword.equals(currentPassword)) {
            throw new BusinessRuleException("新しいパスワードは、現在のパスワードと違うものにしてください。");
        }
        e.changePasswordHash(passwordEncoder.encode(newPassword));
    }
}
