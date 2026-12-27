package jp.businesscore.attendance.employee;

import java.util.List;
import java.util.Optional;
import org.springframework.data.jpa.repository.EntityGraph;
import org.springframework.data.jpa.repository.JpaRepository;
import org.springframework.data.jpa.repository.Query;
import org.springframework.data.repository.query.Param;

/** 社員のリポジトリ。 */
public interface EmployeeRepository extends JpaRepository<Employee, Long> {

    /**
     * 社員番号で社員を探す。
     *
     * @param employeeNo 社員番号
     * @return 見つかった社員（なければ空）
     */
    Optional<Employee> findByEmployeeNo(String employeeNo);

    /**
     * 社員の行をロックする（他の申請の提出と直列にするため。外部キーの参照のロックとは衝突しない
     * {@code FOR NO KEY UPDATE}）。ロックはトランザクションの終わりまで続く。
     *
     * @param employeeNo 社員番号
     * @return 社員の主キー（いなければ空）
     */
    @Query(value = "select e.id from employees e where e.employee_no = :employeeNo for no key update",
            nativeQuery = true)
    Optional<Long> lockByEmployeeNo(@Param("employeeNo") String employeeNo);

    /**
     * 社員番号の社員がいるかを返す。
     *
     * @param employeeNo 社員番号
     * @return いれば true
     */
    boolean existsByEmployeeNo(String employeeNo);

    /**
     * 全社員を、社員番号の順で返す（勤務区分と上長も、1回の問い合わせで一緒に読む）。
     *
     * @return 社員の一覧
     */
    @EntityGraph(attributePaths = {"workPattern", "manager", "department"})
    List<Employee> findAllByOrderByEmployeeNo();

    /**
     * 入社日が登録された有効な社員を、社員番号の順で返す（年次有給休暇の付与の候補・年5日の一覧用。勤務区分も一緒に読む）。
     *
     * @return 社員の一覧
     */
    @EntityGraph(attributePaths = {"workPattern"})
    List<Employee> findByActiveTrueAndHiredOnIsNotNullOrderByEmployeeNo();

    /**
     * 主キーで社員を探す（勤務区分と上長も一緒に読む。画面で使うので、トランザクションの外でも参照できる）。
     *
     * @param id 主キー
     * @return 見つかった社員（なければ空）
     */
    @Override
    @EntityGraph(attributePaths = {"workPattern", "manager", "department"})
    Optional<Employee> findById(Long id);

    /**
     * 指定のロールで、有効な社員を社員番号の順で返す（承認者の候補を探すのに使う）。
     *
     * @param role ロール
     * @return 社員の一覧
     */
    List<Employee> findByRoleAndActiveTrueOrderByEmployeeNo(Role role);

    /**
     * 指定のロールのどれかで、有効な社員を返す（承認者になれる社員をまとめて読むのに使う）。
     *
     * @param roles ロール
     * @return 社員の一覧
     */
    List<Employee> findByRoleInAndActiveTrue(java.util.Collection<Role> roles);

    /**
     * 指定の接頭辞で始まらない社員番号の社員がいるかを返す（本物の社員がいるかの判定に使う）。
     *
     * @param prefix 接頭辞
     * @return いれば true
     */
    @Query("select count(e) > 0 from Employee e where upper(e.employeeNo) not like concat(upper(:prefix), '%')")
    boolean existsByEmployeeNoNotStartingWith(@Param("prefix") String prefix);
}
