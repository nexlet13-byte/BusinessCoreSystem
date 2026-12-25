package jp.businesscore.attendance.route;

import jakarta.persistence.Column;
import jakarta.persistence.Entity;
import jakarta.persistence.EnumType;
import jakarta.persistence.Enumerated;
import jakarta.persistence.GeneratedValue;
import jakarta.persistence.GenerationType;
import jakarta.persistence.Id;
import jakarta.persistence.Table;
import jp.businesscore.attendance.request.RequestType;
import jp.businesscore.attendance.request.RouteStep;
import jp.businesscore.attendance.request.StepResolver;

/** 部署の承認ルートの1段。段の並び全体が、その部署のルートになる。 */
@Entity
@Table(name = "department_routes")
public class DepartmentRoute {

    /** 主キー。 */
    @Id
    @GeneratedValue(strategy = GenerationType.IDENTITY)
    private Long id;

    /** 部署の主キー。 */
    @Column(name = "department_id", nullable = false)
    private Long departmentId;

    /** 申請の種類。 */
    @Enumerated(EnumType.STRING)
    @Column(name = "request_type", nullable = false, length = 30)
    private RequestType requestType;

    /** 段の番号（1から）。 */
    @Column(name = "step_no", nullable = false)
    private int stepNo;

    /** 承認者の決め方。 */
    @Enumerated(EnumType.STRING)
    @Column(nullable = false, length = 30)
    private StepResolver resolver;

    /** 指定した社員の主キー（{@link StepResolver#EMPLOYEE} のときだけ）。 */
    @Column(name = "resolver_employee_id")
    private Long resolverEmployeeId;

    /** JPA 用。 */
    protected DepartmentRoute() {
    }

    /**
     * 段を作る。
     *
     * @param departmentId 部署の主キー
     * @param requestType  申請の種類
     * @param stepNo       段の番号
     * @param step         段の定義
     */
    public DepartmentRoute(Long departmentId, RequestType requestType, int stepNo, RouteStep step) {
        this.departmentId = departmentId;
        this.requestType = requestType;
        this.stepNo = stepNo;
        this.resolver = step.resolver();
        this.resolverEmployeeId = step.employeeId();
    }

    /**
     * 段の定義に変える。
     *
     * @return 段の定義
     */
    public RouteStep toStep() {
        return new RouteStep(resolver, resolverEmployeeId);
    }

    /**
     * 段の番号を返す。
     *
     * @return 段の番号
     */
    public int getStepNo() {
        return stepNo;
    }
}
